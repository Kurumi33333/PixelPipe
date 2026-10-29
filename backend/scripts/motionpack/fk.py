import numpy as np, glb
import pathlib
P=str(pathlib.Path(__file__).resolve().parent / "x/Animation Library[Standard]/Godot/AnimationLibrary_Godot_Standard.glb")
def qmat(q):
    x,y,z,w=q; return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
def slerp(a,b,t):
    d=np.dot(a,b)
    if d<0: b=-b; d=-d
    if d>0.9995: r=a+(b-a)*t; return r/np.linalg.norm(r)
    th=np.arccos(d); return (np.sin((1-t)*th)*a+np.sin(t*th)*b)/np.sin(th)
def sample(js,b,clip,t):
    nodes=js['nodes']; anim=[a for a in js['animations'] if a['name']==clip][0]
    loc={i:{'t':np.array(n.get('translation',[0,0,0]),float),'r':np.array(n.get('rotation',[0,0,0,1]),float),'s':np.array(n.get('scale',[1,1,1]),float)} for i,n in enumerate(nodes)}
    dur=0
    for ch in anim['channels']:
        s=anim['samplers'][ch['sampler']]; ts=glb.acc(js,b,s['input'])[:,0]; vs=glb.acc(js,b,s['output']); dur=max(dur,ts[-1])
        tt=min(t,ts[-1]); k=max(0,min(len(ts)-2,np.searchsorted(ts,tt,'right')-1)); f=(tt-ts[k])/(ts[k+1]-ts[k]) if ts[k+1]>ts[k] else 0
        p=ch['target']['path']; n=ch['target']['node']
        if p=='rotation': loc[n]['r']=slerp(vs[k],vs[k+1],f)
        elif p=='translation': loc[n]['t']=vs[k]*(1-f)+vs[k+1]*f
    par={}
    for i,n in enumerate(nodes):
        for c in n.get('children',[]): par[c]=i
    W={}
    def world(i):
        if i in W: return W[i]
        m=np.eye(4); m[:3,:3]=qmat(loc[i]['r'])*loc[i]['s']; m[:3,3]=loc[i]['t']
        W[i]=(world(par[i]) if i in par else np.eye(4))@m; return W[i]
    return {nodes[i]['name']:world(i)[:3,3] for i in range(len(nodes))}
def duration(js,b,clip):
    anim=[a for a in js['animations'] if a['name']==clip][0]
    return max(glb.acc(js,b,s['input'])[-1,0] for s in anim['samplers'])
