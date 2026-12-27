// Unity rendering plug-in for the D3D11 player. A deferred command list
// keeps bindings private and restores the immediate context on completion.
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <objbase.h>
#include "bytecode.h"

typedef struct {
    ID3D11Texture2D *color, *depth, *atlas, *layer, *layerDepth;
    float uniforms[128];
} Frame;
static ID3D11Device *device;
static ID3D11DeviceContext *deferred;
static ID3D11VertexShader *vs;
static ID3D11PixelShader *ps;
static ID3D11BlendState *blend;
static ID3D11Buffer *constants;
static ID3D11SamplerState *pcf;
static volatile LONG status;

#define DROP(p) do{if(p){(p)->lpVtbl->Release(p);(p)=NULL;}}while(0)
static void reset(void){
    DROP(deferred); DROP(vs); DROP(ps); DROP(blend); DROP(constants); DROP(pcf); DROP(device);
}
static int setup(ID3D11Device *d){
    if(d==device && deferred && ps && vs && blend && constants && pcf)return 1;
    reset();
    device=d; ID3D11Device_AddRef(d);
    D3D11_BLEND_DESC b={0};
    b.RenderTarget[0]=(D3D11_RENDER_TARGET_BLEND_DESC){TRUE,D3D11_BLEND_ONE,D3D11_BLEND_INV_SRC_ALPHA,D3D11_BLEND_OP_ADD,D3D11_BLEND_ZERO,D3D11_BLEND_ONE,D3D11_BLEND_OP_ADD,7};
    D3D11_BUFFER_DESC cb={sizeof(((Frame*)0)->uniforms),D3D11_USAGE_DEFAULT,D3D11_BIND_CONSTANT_BUFFER,0,0,0};
    D3D11_SAMPLER_DESC samp={0};
    samp.Filter=D3D11_FILTER_COMPARISON_MIN_MAG_LINEAR_MIP_POINT;
    samp.AddressU=samp.AddressV=samp.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;
    samp.ComparisonFunc=D3D11_COMPARISON_GREATER_EQUAL;
    samp.MaxAnisotropy=1;
    return SUCCEEDED(ID3D11Device_CreateDeferredContext(d,0,&deferred)) &&
           SUCCEEDED(ID3D11Device_CreateVertexShader(d,vertex,sizeof(vertex),NULL,&vs)) &&
           SUCCEEDED(ID3D11Device_CreatePixelShader(d,pixel,sizeof(pixel),NULL,&ps)) &&
           SUCCEEDED(ID3D11Device_CreateBuffer(d,&cb,NULL,&constants)) &&
           SUCCEEDED(ID3D11Device_CreateBlendState(d,&b,&blend)) &&
           SUCCEEDED(ID3D11Device_CreateSamplerState(d,&samp,&pcf));
}
static DXGI_FORMAT readable(DXGI_FORMAT f){
    switch(f){
        case DXGI_FORMAT_R16_TYPELESS: return DXGI_FORMAT_R16_UNORM;
        case DXGI_FORMAT_R32_TYPELESS: return DXGI_FORMAT_R32_FLOAT;
        case DXGI_FORMAT_R24G8_TYPELESS: return DXGI_FORMAT_R24_UNORM_X8_TYPELESS;
        case DXGI_FORMAT_R32G8X24_TYPELESS: return DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS;
        case DXGI_FORMAT_R16G16B16A16_TYPELESS: return DXGI_FORMAT_R16G16B16A16_FLOAT;
        case DXGI_FORMAT_R8G8B8A8_TYPELESS: return DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
        default: return f;
    }
}
static ID3D11ShaderResourceView *view(ID3D11Texture2D *t){
    if(!t)return NULL;
    D3D11_TEXTURE2D_DESC td;
    ID3D11Texture2D_GetDesc(t,&td);
    if(td.SampleDesc.Count!=1 || td.ArraySize!=1)return NULL;
    D3D11_SHADER_RESOURCE_VIEW_DESC sv={0};
    sv.Format=readable(td.Format); sv.ViewDimension=D3D11_SRV_DIMENSION_TEXTURE2D;
    sv.Texture2D.MipLevels=1;
    ID3D11ShaderResourceView *ret=NULL;
    ID3D11Device_CreateShaderResourceView(device,(ID3D11Resource*)t,&sv,&ret);
    return ret;
}
static int draw(Frame *f){
    if(!f->color || !f->depth)return -1;
    ID3D11Device *d=NULL;
    ID3D11Texture2D_GetDevice(f->color,&d);
    if(!d)return -2;
    int ready=setup(d);
    DROP(d);
    if(!ready)return -3;
    D3D11_TEXTURE2D_DESC td;
    ID3D11Texture2D_GetDesc(f->color,&td);
    D3D11_RENDER_TARGET_VIEW_DESC rt={0};
    rt.Format=readable(td.Format); rt.ViewDimension=D3D11_RTV_DIMENSION_TEXTURE2D;
    ID3D11RenderTargetView *out=NULL;
    if(FAILED(ID3D11Device_CreateRenderTargetView(device,(ID3D11Resource*)f->color,&rt,&out)))return -100-td.Format;
    ID3D11ShaderResourceView *srv[]={view(f->depth),view(f->atlas),view(f->layer),view(f->layerDepth)};
    if(!srv[0] || (f->layer && (!srv[2] || !srv[3]))){
        int error=srv[0]?-6:-4;
        DROP(out);
        for(int i=0;i<4;i++)DROP(srv[i]);
        return error;
    }
    int code=srv[1]?2:1;
    if(!srv[1]) f->uniforms[111]=0;
    D3D11_VIEWPORT viewport={0,0,(float)td.Width,(float)td.Height,0,1};
    ID3D11DeviceContext *c=deferred;
    ID3D11DeviceContext_UpdateSubresource(c,(ID3D11Resource*)constants,0,NULL,f->uniforms,0,0);
    ID3D11DeviceContext_RSSetViewports(c,1,&viewport);
    ID3D11DeviceContext_OMSetRenderTargets(c,1,&out,NULL);
    ID3D11DeviceContext_OMSetBlendState(c,blend,NULL,0xffffffff);
    ID3D11DeviceContext_IASetPrimitiveTopology(c,D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    ID3D11DeviceContext_VSSetShader(c,vs,NULL,0);
    ID3D11DeviceContext_PSSetShader(c,ps,NULL,0);
    ID3D11DeviceContext_PSSetConstantBuffers(c,0,1,&constants);
    ID3D11DeviceContext_PSSetSamplers(c,0,1,&pcf);
    ID3D11DeviceContext_PSSetShaderResources(c,0,4,srv);
    ID3D11DeviceContext_Draw(c,3,0);
    ID3D11CommandList *cmd=NULL;
    if(SUCCEEDED(ID3D11DeviceContext_FinishCommandList(c,FALSE,&cmd))){
        ID3D11DeviceContext *im=NULL;
        ID3D11Device_GetImmediateContext(device,&im);
        ID3D11DeviceContext_ExecuteCommandList(im,cmd,TRUE);
        DROP(im); DROP(cmd);
    }else code=-5;
    for(int i=0;i<4;i++)DROP(srv[i]);
    DROP(out);
    return code;
}
static void __stdcall render(int event,void *data){
    if(event==0){reset();return;}
    Frame *f=(Frame*)data;
    if(f){InterlockedExchange(&status,draw(f));CoTaskMemFree(data);}
}
__declspec(dllexport) void * __stdcall PrismEvent201(void){return (void*)render;}
__declspec(dllexport) int __stdcall PrismStatus(void){return (int)status;}
