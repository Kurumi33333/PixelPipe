import json,struct,numpy as np
def load(path):
    b=open(path,'rb').read(); _,_,_=struct.unpack('<III',b[:12]); o=12; js=None; bin_=None
    while o<len(b):
        l,t=struct.unpack('<II',b[o:o+8]); d=b[o+8:o+8+l]; o+=8+l
        if t==0x4E4F534A: js=json.loads(d)
        elif t==0x004E4942: bin_=d
    return js,bin_
def acc(js,bin_,i):
    a=js['accessors'][i]; bv=js['bufferViews'][a['bufferView']]
    n={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
    dt={5126:np.float32,5123:np.uint16,5125:np.uint32,5121:np.uint8}[a['componentType']]
    off=bv.get('byteOffset',0)+a.get('byteOffset',0)
    return np.frombuffer(bin_,dt,a['count']*n,off).reshape(a['count'],n)
