// Orthographic model pass. Keep screen coordinates in the same convention as
// RouteCamera.Map so the original pins, route and annotations stay registered.
cbuffer Frame : register(b0) {
    float4 axisX, axisY, axisZ;    // pixel scale in xyz, offset in w
    float4 viewport;              // 2/width, 2/height, inverse depth range, samples per axis
    float4 background;            // RGB and dim fraction
};
struct Vertex {
    float4 pos : SV_Position;
    float3 view : TEXCOORD0;
    nointerpolation uint2 part : TEXCOORD1;
};
Vertex Project(float3 position : POSITION, uint2 part : COLOR) {
    Vertex v;
    float4 p=float4(position,1);
    v.view=float3(dot(axisX,p),dot(axisY,p),dot(axisZ,p));
    v.pos=float4(v.view.x*viewport.x-1,1-v.view.y*viewport.y,
                 .5-v.view.z*viewport.z,1);
    v.part=part;
    return v;
}
struct Surface {
    float4 color : SV_Target0;
    float4 detail : SV_Target1;
};
Surface Light(Vertex v) {
    float3 n=normalize(cross(ddx(v.view),ddy(v.view)));
    float diffuse=saturate(dot(n,float3(-.38,-.48,.79)));
    uint c=v.part.x;
    float3 rgb=float3((c>>16)&255,(c>>8)&255,c&255);
    rgb=saturate((rgb*(.54+.47*diffuse+.08*n.z)+4+10*diffuse*diffuse*diffuse)/255);
    Surface s;
    s.color=float4(lerp(rgb,background.rgb,background.a),1);
    s.detail=float4(n.xy,v.view.z,v.part.y);
    return s;
}
struct Output {
    float4 color : SV_Target0;
    float2 hit : SV_Target1; // batch index, signed RouteCamera depth in display pixels
};
float4 Screen(uint id : SV_VertexID) : SV_Position {
    return float4(id==1?3:-1,id==2?-3:1,0,1);
}

Texture2D<float4> colors : register(t0);
Texture2D<float4> details : register(t1);
bool Edge(float4 a,float4 b) {
    return b.w==0 || abs(a.z-b.z)>3.5 || any(abs(a.xy-b.xy)>.65);
}
float Shadow(float4 p,float threshold) {
    return p.w!=0 && p.z>threshold ? 1 : 0;
}
float3 Shade(int2 at,float4 s) {
    float3 rgb=colors[at].rgb;
    if(s.w==0)return rgb;
    int2 x=int2(1,0),y=int2(0,1);
    bool fine=viewport.w>1;
    float l=256;
    if(Edge(s,details[at-x]) || Edge(s,details[at-y]))l=fine?135:182;
    else if(fine && (Edge(s,details[at+x]) || Edge(s,details[at+y])))l=181;
    int d=fine?8:4;
    float threshold=s.z+.72*d;
    l-=17*Shadow(details[at-x*d],threshold)+12*Shadow(details[at+x*d],threshold);
    l-=22*Shadow(details[at-y*d],threshold)+12*Shadow(details[at+y*d],threshold);
    return rgb*(l/256);
}
Output Resolve(float4 pos : SV_Position) {
    int2 at=int2(pos.xy)*int(viewport.w);
    float4 s=details[at];
    float3 rgb=Shade(at,s);
    if(viewport.w>1) {
        int2 x=at+int2(1,0),y=at+int2(0,1),xy=at+int2(1,1);
        float4 a=details[x],b=details[y],c=details[xy];
        rgb=(rgb+Shade(x,a)+Shade(y,b)+Shade(xy,c))*.25;
        // Preserve thin occluders. Empty samples have no depth, even when
        // the visible surface is on the negative side of the scene center.
        if(a.w!=0 && (s.w==0 || a.z>s.z))s=a;
        if(b.w!=0 && (s.w==0 || b.z>s.z))s=b;
        if(c.w!=0 && (s.w==0 || c.z>s.z))s=c;
    }
    Output o;
    o.color=float4(rgb,1);
    o.hit=float2(s.w,(s.z-axisZ.w)/viewport.w);
    return o;
}
