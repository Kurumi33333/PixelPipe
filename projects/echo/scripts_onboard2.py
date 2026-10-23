"""One-off: batch-2 creatures. Split the document with the Agent, build characters, import concept crops as design sheets
(where the concept board has the creature), redraft bibles from the picture. Creatures without a crop get a design sheet drawn later."""
import json, urllib.request
B = 'http://localhost:8000/api/projects/echo'
def call(m, path, body=None, t=1800):
    r = urllib.request.Request(B + path, data=json.dumps(body).encode() if body is not None else None, headers={'Content-Type': 'application/json'}, method=m)
    return json.load(urllib.request.urlopen(r, timeout=t))
CROP = {'苔绒团': 'mossball', '铃尾兔': 'bellrabbit', '纸翼蛾': 'papermoth', '岩壳龟': 'rockturtle', '青角鹿': 'greenstag', '浮海灵': 'floatjelly',
        '星痕狐': 'starfox', '晶鸣鸟': 'crystalbird', '双生灵鹿': 'twindeer', '虚空花兽': 'voidflower', '回响巨眼': 'echoeye', '星渊鲸': 'abysswhale'}
text = open(r'D:\Code_project\PixelPipe\projects\echo\roster_batch2.md', encoding='utf-8').read()
print(call('POST', '/roster/import', {'text': text}), flush=True)
roster = call('GET', '/roster')
entries = roster if isinstance(roster, list) else roster.get('entries', roster)
new = [e for e in entries if not e.get('character_id') and any(k in e['name'] for k in CROP) or e['name'] == '遗迹守卫']
print([(e['id'], e['name'], e['template']) for e in new], flush=True)
print(call('POST', '/roster/build', {'ids': [e['id'] for e in new], 'confirm': False}), flush=True)
for e in new:
    cid = e['id']
    key = next((v for k, v in CROP.items() if k in e['name']), None)
    if not key:
        print('no crop', cid, flush=True); continue
    call('POST', f'/characters/{cid}/sheets/import', {'path': rf'D:\Code_project\PixelPipe\projects\echo\concept\sheets\{key}.png', 'approve': True})
    d = call('POST', f'/characters/{cid}/bible/draft')
    b = d['bible']
    fields = {k: b[k] for k in ('description', 'key_features', 'forbidden', 'proportions', 'outfit', 'accessories', 'palette')}
    call('PUT', f'/characters/{cid}/bible', {'fields': fields, 'confirm': True})
    print('done', cid, flush=True)
