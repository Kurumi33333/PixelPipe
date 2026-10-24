import sys,json,subprocess,shutil,time,re
sys.path.insert(0,'.')
from pathlib import Path
from pixelpipe.workbench import get_workbench
wb=get_workbench('echo'); sid=int(sys.argv[1])
spec=wb.spec(sid) if hasattr(wb,'spec') else None
refs=[str(Path(r).resolve()) for r in wb._refs(spec)]
out=Path('../spikes/nanobanana')/f'run_{sid}'; out.mkdir(parents=True,exist_ok=True)
p=spec['prompt'].replace('Call your built-in image generation tool exactly ONCE, then reply "done" and stop.','')
(out/'prompt.md').write_text(p,encoding='utf-8')
instr=("Call your generate_image tool exactly ONCE, then reply done. Pass ImagePaths="+json.dumps(refs)+" (reference images, in this order: design sheet first, pixel reference/pose guide last), AspectRatio 3:2, ImageName pixelpipe_sheet, and as Prompt exactly the text below. Do not run other tools.\n\n"+p)
t=time.time()
r=subprocess.run(['agy','-p',instr,'--output-format','stream-json','--dangerously-skip-permissions','--print-timeout','300s'],capture_output=True,text=True,encoding='utf-8')
(out/'events.jsonl').write_text(r.stdout,encoding='utf-8'); (out/'stderr.txt').write_text(r.stderr,encoding='utf-8')
print('rc',r.returncode,round(time.time()-t),'s'); print(re.findall(r'saved at ([^"\n]*?\.(?:jpg|png))',r.stdout.replace('\\','/')))
print(r.stdout[-600:])
