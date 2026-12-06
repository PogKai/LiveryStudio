// Livery Studio base paint, up to four pictures in one draw: the vertex's slot (UV1.y) picks the picture. Opaque cutout, lit like the part under it.
Shader "LiveryStudio/Cutout4"
{
    Properties
    {
        _Tex0 ("Paint 0", 2D) = "white" {}
        _Tex1 ("Paint 1", 2D) = "white" {}
        _Tex2 ("Paint 2", 2D) = "white" {}
        _Tex3 ("Paint 3", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.5
        _SpecColor ("Specular colour", Color) = (0.05, 0.05, 0.05, 1)
        _Shininess ("Shininess", Range(0.01, 1)) = 0.3
        _Brightness ("Brightness", Range(0, 2)) = 0.77
        _OffsetFactor ("Depth offset factor", Float) = -1
        _OffsetUnits ("Depth offset units", Float) = -1
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+100" "RenderType" = "TransparentCutout" "IgnoreProjector" = "True" }
        Offset [_OffsetFactor], [_OffsetUnits]
        CGPROGRAM
        #pragma surface surf BlinnPhong vertex:vert
        #pragma target 3.0
        sampler2D _Tex0, _Tex1, _Tex2, _Tex3; fixed _Cutoff; fixed _Shininess; fixed _Brightness;
        struct Input { float2 uv_Tex0; float depth; float slot; };
        void vert (inout appdata_full v, out Input o) { UNITY_INITIALIZE_OUTPUT(Input, o); o.depth = v.texcoord1.x; o.slot = v.texcoord1.y; }
        void surf (Input IN, inout SurfaceOutput o)
        {
            clip(0.5 - abs(IN.depth));
            clip(float4(IN.uv_Tex0, 1 - IN.uv_Tex0));
            float2 dx = ddx(IN.uv_Tex0), dy = ddy(IN.uv_Tex0);
            int slot = (int)(IN.slot + 0.5);
            fixed4 c = slot == 0 ? tex2Dgrad(_Tex0, IN.uv_Tex0, dx, dy) : slot == 1 ? tex2Dgrad(_Tex1, IN.uv_Tex0, dx, dy) : slot == 2 ? tex2Dgrad(_Tex2, IN.uv_Tex0, dx, dy) : tex2Dgrad(_Tex3, IN.uv_Tex0, dx, dy);
            clip(c.a - _Cutoff);
            o.Albedo = c.rgb * _Brightness; o.Alpha = 1; o.Specular = _Shininess; o.Gloss = 1;
        }
        ENDCG
    }
    Fallback Off
}
