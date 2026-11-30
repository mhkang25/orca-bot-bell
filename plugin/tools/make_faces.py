# 개발용: Orca 설치본의 마스코트·옷 그림을 플러그인 assets 로 옮긴다(배포 zip 에는 이 스크립트가 들어가지 않는다).
#   python -I plugin\tools\make_faces.py [<Orca resources\app.asar.unpacked\out\renderer\assets>]
# - assets/mascots/<ID>.png   : <ID>-*.webp(512px, rim 아님)를 128px RGBA PNG 로
# - assets/mascots/rim/<ID>.png : 어두운 타일 색에서 마스코트 밑에 까는 밝은 테두리(<ID>-rim-*.webp)
# - assets/outfits/<옷>/<ID>.png : 옷 그림. 큰 그림(art)을 마스코트 128 칸 기준 크기(at 의 w·h)로 줄인 것
# - assets/outfits/at.json    : { 옷: { ID: [x, y, w, h] } }  (128 칸 기준, Orca 가 옷을 놓는 자리)
# PNG 는 8비트 RGBA, 인터레이스 없이 쓴다(플러그인의 src/png.ts 가 그 모양만 읽는다).
import base64, glob, io, json, os, re, sys
from PIL import Image

src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.environ['LOCALAPPDATA'], 'Programs', 'orca', 'resources', 'app.asar.unpacked', 'out', 'renderer', 'assets')
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets')
SIZE = 128

def save(im, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    im.convert('RGBA').save(path, 'PNG', optimize=True)

mascots = []
for f in sorted(glob.glob(os.path.join(src, '*.webp'))):
    m = re.match(r'^([A-Z][0-9])-[A-Za-z0-9_-]+\.webp$', os.path.basename(f))
    if not m or '-rim-' in f:
        continue
    mascots.append(m.group(1))
    save(Image.open(f).resize((SIZE, SIZE), Image.LANCZOS), os.path.join(root, 'mascots', m.group(1) + '.png'))
    # 어두운 타일 색일 때 마스코트 밑에 까는 밝은 테두리(<ID>-rim-*.webp)
    for r in glob.glob(os.path.join(src, m.group(1) + '-rim-*.webp')):
        save(Image.open(r).resize((SIZE, SIZE), Image.LANCZOS), os.path.join(root, 'mascots', 'rim', m.group(1) + '.png'))

at_all = {}
names = {}
for f in glob.glob(os.path.join(src, '*.json')):
    m = re.match(r'^([a-z-]+)-[A-Za-z0-9_-]{8}\.json$', os.path.basename(f))
    if not m:
        continue
    try:
        j = json.load(open(f, encoding='utf-8'))
    except Exception:
        continue
    if not isinstance(j, dict) or not all(isinstance(v, dict) and 'art' in v for v in j.values()):
        continue
    kind = 'small' if any('at' in v for v in j.values()) else 'large'
    names.setdefault(m.group(1), {})[kind] = j

for outfit, pair in sorted(names.items()):
    small, large = pair.get('small'), pair.get('large')
    if not small:
        continue
    at_all[outfit] = {}
    for mid, layer in small.items():
        x, y, w, h = layer['at']
        art = (large or {}).get(mid, layer)['art']
        im = Image.open(io.BytesIO(base64.b64decode(art)))
        save(im.resize((max(1, round(w)), max(1, round(h))), Image.LANCZOS), os.path.join(root, 'outfits', outfit, mid + '.png'))
        at_all[outfit][mid] = [round(x), round(y), round(w), round(h)]

os.makedirs(os.path.join(root, 'outfits'), exist_ok=True)
json.dump(at_all, open(os.path.join(root, 'outfits', 'at.json'), 'w', encoding='utf-8'), indent=1, sort_keys=True)
print('mascots', len(mascots), 'outfits', {k: len(v) for k, v in at_all.items()})
