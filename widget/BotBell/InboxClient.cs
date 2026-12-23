using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace BotBell;

/// <summary>알림 한 건. 플러그인 src/model.ts 의 Notice 와 같은 모양.</summary>
public sealed class Notice
{
    public string Id { get; set; } = "";
    /// <summary>question(봇의 질문) 또는 message(봇이 보낸 메시지).</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Bot { get; set; } = "";
    public string? BotId { get; set; }
    /// <summary>봇이 있는 페어링된 Orca 서버 이름. 이 PC 의 봇이면 null.</summary>
    public string? Server { get; set; }
    public int? ItemNumber { get; set; }
    public long At { get; set; }
    public bool Unread { get; set; }
}

public sealed class InboxState
{
    public long Rev { get; set; }
    public int Unread { get; set; }
    public List<Notice> Items { get; set; } = new();
    /// <summary>봇 열쇠 -> 얼굴 버전(0.3.4). 바뀌면 받아 둔 얼굴을 버리고 다시 받는다. 예전 플러그인이면 비어 있다.</summary>
    public Dictionary<string, string>? Faces { get; set; }
    /// <summary>플러그인 설정(0.5.0). 예전 플러그인이면 null.</summary>
    public InboxSettings? Settings { get; set; }
}

public sealed class InboxSettings
{
    public bool AutoClearRead { get; set; } = true;
}

/// <summary>
/// 플러그인 워커가 127.0.0.1 에 연 HTTP 에 붙는다. 포트와 토큰은
/// %LOCALAPPDATA%\OrcaInbox\endpoint.json 에서 읽고, 실패하면 다시 읽는다.
/// </summary>
public sealed class InboxClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };
    private readonly Dictionary<string, BitmapImage?> _avatars = new();
    /// <summary>얼굴을 못 받은 시각. 다른 PC 봇 얼굴은 워커가 나중에 받아 오므로 1분 뒤 다시 물어본다.</summary>
    private readonly Dictionary<string, DateTime> _avatarMissAt = new();
    /// <summary>마지막으로 본 얼굴 버전.</summary>
    private readonly Dictionary<string, string> _faceVersions = new();
    private string? _baseUrl;
    private string? _token;

    public string EndpointFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrcaInbox", "endpoint.json");

    public async Task<InboxState?> GetStateAsync()
    {
        return await SendAsync<InboxState>(HttpMethod.Get, "/api/state", null);
    }

    public Task<InboxState?> RemoveAsync(string id) => SendAsync<InboxState>(HttpMethod.Post, "/api/remove", new { id });
    /// <summary>
    /// '알림 모두 지우기': 메시지(다른 PC 봇 것도)를 전부 지우고 질문만 남긴다(0.3.2).
    /// 0.3.1 플러그인은 /api/clear 를 모르므로, 받지 못하면 예전 /api/markAll(그때는 모두 읽음)로 한 번 더 보낸다.
    /// </summary>
    public async Task<InboxState?> ClearMessagesAsync()
    {
        return await SendAsync<InboxState>(HttpMethod.Post, "/api/clear", new { })
            ?? await SendAsync<InboxState>(HttpMethod.Post, "/api/markAll", new { });
    }
    /// <summary>'읽은 채팅 알림 자동 지우기' 켜기/끄기(0.5.0).</summary>
    public Task<InboxState?> SetAutoClearAsync(bool on) => SendAsync<InboxState>(HttpMethod.Post, "/api/settings", new { autoClearRead = on });
    public Task<InboxState?> RefreshAsync() => SendAsync<InboxState>(HttpMethod.Post, "/api/refresh", new { });

    /// <summary>Orca 가 그 봇 채팅(작업공간)을 연다. 메시지는 목록에서 지우고, 질문은 읽음 처리한다.</summary>
    public async Task<bool> OpenAsync(string id)
    {
        var result = await SendAsync<OpenResult>(HttpMethod.Post, "/api/open", new { id });
        if (result == null) return false;
        return result.Opened;
    }

    /// <summary>
    /// 알림을 보낸 채팅을 연다(0.5.3). 플러그인이 그 채팅을 열었을 때만 true. 다른 PC 봇·채팅 id 없음·실패·예전 플러그인이면
    /// false 라서 위젯이 딥링크로 봇 Home 을 연다. 시간이 다 되면 다시 보내지 않는다(같은 채팅 열기가 두 번 돌지 않게).
    /// </summary>
    public async Task<bool> OpenChatAsync(string id)
    {
        var result = await SendAsync<OpenResult>(HttpMethod.Post, "/api/open", new { id, chatOnly = true }, retryOnTimeout: false);
        return result?.Chat == true;
    }

    /// <summary>봇 얼굴. 한 번 받은 것은 기억한다. 없으면 null.</summary>
    public async Task<BitmapImage?> GetAvatarAsync(string botId)
    {
        if (_avatars.TryGetValue(botId, out var cached)) return cached;
        if (_avatarMissAt.TryGetValue(botId, out var missAt) && DateTime.UtcNow - missAt < TimeSpan.FromMinutes(1)) return null;
        BitmapImage? image = null;
        try
        {
            if (EnsureEndpoint())
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/api/avatar?bot={Uri.EscapeDataString(botId)}");
                request.Headers.Add("x-orca-inbox-token", _token);
                using var response = await _http.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    var bytes = await response.Content.ReadAsByteArrayAsync();
                    image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 64;
                    image.StreamSource = new MemoryStream(bytes);
                    image.EndInit();
                    image.Freeze();
                }
            }
        }
        catch (Exception)
        {
            image = null;
        }
        if (image != null) { _avatars[botId] = image; _avatarMissAt.Remove(botId); }
        else _avatarMissAt[botId] = DateTime.UtcNow;
        return image;
    }

    /// <summary>
    /// 얼굴 버전이 바뀐 봇(얼굴을 바꿈, 또는 다른 PC 에 새로 생겨 이제야 얼굴 정보가 옴)은
    /// 받아 둔 이미지와 '못 받음' 기록을 지워 다음 그릴 때 다시 받게 한다.
    /// </summary>
    private void NoteFaces(Dictionary<string, string>? faces)
    {
        if (faces == null) return;
        foreach (var (botId, version) in faces)
        {
            if (_faceVersions.TryGetValue(botId, out var known) && known == version) continue;
            var first = _faceVersions.ContainsKey(botId) == false;
            _faceVersions[botId] = version;
            // 처음 보는 봇은 지울 것이 없다(아직 안 받았거나, 받은 것이 지금 버전)
            if (first) continue;
            _avatars.Remove(botId);
            _avatarMissAt.Remove(botId);
        }
    }

    private bool EnsureEndpoint()
    {
        if (_baseUrl != null) return true;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(EndpointFile));
            var port = doc.RootElement.GetProperty("port").GetInt32();
            _token = doc.RootElement.GetProperty("token").GetString();
            _baseUrl = $"http://127.0.0.1:{port}";
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, bool retryOnTimeout = true) where T : class
    {
        // 워커가 다시 뜨면 포트·토큰이 바뀌므로, 한 번 실패하면 endpoint.json 을 다시 읽고 한 번 더 해 본다.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (EnsureEndpoint() == false) return null;
            try
            {
                using var request = new HttpRequestMessage(method, _baseUrl + path);
                request.Headers.Add("x-orca-inbox-token", _token);
                if (body != null) request.Content = JsonContent.Create(body);
                using var response = await _http.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<T>(_json);
                    if (result is InboxState state) NoteFaces(state.Faces);
                    return result;
                }
            }
            catch (TaskCanceledException) when (retryOnTimeout == false)
            {
                // 워커가 답을 늦게 하는 것(포트가 바뀐 것이 아님): 다시 보내지 않는다
                return null;
            }
            catch (Exception)
            {
                // 아래에서 연결 정보를 버리고 다시 시도한다.
            }
            _baseUrl = null;
            _avatars.Clear();
            _avatarMissAt.Clear();
        }
        return null;
    }

    public void Dispose() => _http.Dispose();

    private sealed class OpenResult
    {
        [JsonPropertyName("opened")] public bool Opened { get; set; }
        /// <summary>알림을 보낸 채팅을 열었는지(0.5.3 플러그인). 예전 플러그인은 보내지 않아 false.</summary>
        [JsonPropertyName("chat")] public bool Chat { get; set; }
    }
}
