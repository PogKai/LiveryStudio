// Livery Studio base paint: opaque where the picture has paint, lit like the part under it, so it works with forward and deferred rendering.
Shader "LiveryStudio/Cutout"
{
    Properties
    {
        _MainTex ("Paint", 2D) = "white" {}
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
        sampler2D _MainTex; fixed _Cutoff; fixed _Shininess; fixed _Brightness;
        struct Input { float2 uv_MainTex; float depth; };
        void vert (inout appdata_full v, out Input o) { UNITY_INITIALIZE_OUTPUT(Input, o); o.depth = v.texcoord1.x; }
        void surf (Input IN, inout SurfaceOutput o)
        {
            clip(0.5 - abs(IN.depth));
            clip(float4(IN.uv_MainTex, 1 - IN.uv_MainTex));
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex);
            clip(c.a - _Cutoff);
            o.Albedo = c.rgb * _Brightness; o.Alpha = 1; o.Specular = _Shininess; o.Gloss = 1;
        }
        ENDCG
    }
    Fallback Off
}
