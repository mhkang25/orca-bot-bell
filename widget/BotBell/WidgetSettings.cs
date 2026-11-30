using System.IO;
using System.Text.Json;

namespace BotBell;

/// <summary>종 위치와 마지막 필터. %LOCALAPPDATA%\OrcaInbox\widget.json 에 남긴다.</summary>
public sealed class WidgetSettings
{
    /// <summary>예전 형식의 종 위치(DIP). X/Y 가 없을 때만 쓴다.</summary>
    public double? Left { get; set; }
    public double? Top { get; set; }
    /// <summary>종 위치(화면 장치 픽셀, 왼쪽 위). 여러 모니터·배율에서도 그대로 맞는다.</summary>
    public int? X { get; set; }
    public int? Y { get; set; }
    public string Filter { get; set; } = "all";
    /// <summary>안 읽은 알림이 남아 있을 때 깜빡여 알리는 주기(초). 0 이면 끈다. 기본 30초.</summary>
    public int ReminderSeconds { get; set; } = 30;
    /// <summary>종 아이콘(과 우클릭 메뉴) 스타일: "white" 또는 "black". 기본 화이트.</summary>
    public string BellTheme { get; set; } = "white";
    /// <summary>알림 목록 창 스타일: "white" 또는 "black". 기본 화이트.</summary>
    public string ListTheme { get; set; } = "white";
    /// <summary>새 알림 때 날아오는 모양: "face"(그 봇 얼굴) 또는 "letter"(편지). 기본 봇 얼굴.</summary>
    public string Flier { get; set; } = "face";

    public string FilePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrcaInbox", "widget.json");

    public void Load()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<WidgetSettings>(File.ReadAllText(FilePath()));
            if (saved == null) return;
            Left = saved.Left;
            X = saved.X;
            Y = saved.Y;
            ReminderSeconds = Math.Max(0, saved.ReminderSeconds);
            BellTheme = saved.BellTheme == "black" ? "black" : "white";
            ListTheme = saved.ListTheme == "black" ? "black" : "white";
            Flier = saved.Flier == "letter" ? "letter" : "face";
            Top = saved.Top;
            // 없어진 필터(안 읽음, 예전의 입력 필요·실패 등)는 전체로 돌린다
            Filter = saved.Filter is "all" or "question" or "message" ? saved.Filter : "all";
        }
        catch (Exception)
        {
            // 처음 실행이거나 파일이 깨졌으면 기본값으로 둔다.
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath())!);
            File.WriteAllText(FilePath(), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // 위치를 못 남겨도 위젯은 계속 돈다.
        }
    }
}
