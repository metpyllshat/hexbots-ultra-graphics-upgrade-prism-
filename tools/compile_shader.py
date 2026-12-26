"""Build the two Direct3D 11 shader stages using Windows' own compiler."""
from ctypes import *
from pathlib import Path
import sys
src = Path("native/atmosphere.hlsl").read_text(encoding="utf-8-sig").encode()
compile_stage = WinDLL("d3dcompiler_47").D3DCompile
compile_stage.restype = c_long
def contents(blob):
    vtbl = cast(blob,POINTER(POINTER(c_void_p))).contents
    addr = WINFUNCTYPE(c_void_p,c_void_p)(vtbl[3])(blob)
    size = WINFUNCTYPE(c_size_t,c_void_p)(vtbl[4])(blob)
    return string_at(addr,size)
result = ""
for entry,stage in [(b"vertex",b"vs_5_0"),(b"pixel",b"ps_5_0")]:
    code = c_void_p()
    err = c_void_p()
    hr = compile_stage(src,c_size_t(len(src)),None,None,None,entry,stage,1<<15,0,byref(code),byref(err))
    if err.value: print(contents(err).rstrip(b"\\x00").decode(errors="replace"))
    if hr < 0: sys.exit(1)
    result += "static const unsigned char "+entry.decode()+"[]={"+",".join(map(str,contents(code)))+"};\n"
Path("native/bytecode.h").write_text(result)

