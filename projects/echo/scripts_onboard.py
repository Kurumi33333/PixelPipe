"""One-off: build batch-1 roster entries into characters, import concept crops as design sheets, redraft bibles from the picture."""
import json, sys, urllib.request
B = 'http://localhost:8000/api/projects/echo'
def call(m, path, body=None, t=900):
    r = urllib.request.Request(B + path, data=json.dumps(body).encode() if body is not None else None, headers={'Content-Type': 'application/json'}, method=m)
    return json.load(urllib.request.urlopen(r, timeout=t))
MAP = {'human_adventurer': 'adventurer', 'human_mage': 'mage', 'human_knight': 'knight', 'beastfolk_cat': 'cat_ranger', 'beastfolk_fox': 'fox_enchantress',
       'oni_warrior': 'oni_warrior', 'oni_sorceress': 'oni_sorceress', 'demon_king': 'demon_king', 'divine_child': 'saintess'}
ids = list(MAP)
print(call('POST', '/roster/build', {'ids': ids, 'confirm': False}), flush=True)
for cid, crop in MAP.items():
    call('POST', f'/characters/{cid}/sheets/import', {'path': rf'D:\Code_project\PixelPipe\projects\echo\concept\sheets\{crop}.png', 'approve': True})
    d = call('POST', f'/characters/{cid}/bible/draft')
    b = d['bible']
    fields = {k: b[k] for k in ('description', 'key_features', 'forbidden', 'proportions', 'outfit', 'accessories', 'palette')}
    call('PUT', f'/characters/{cid}/bible', {'fields': fields, 'confirm': True})
    print('done', cid, flush=True)
