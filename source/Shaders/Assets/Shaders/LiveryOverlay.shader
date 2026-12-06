// Livery Studio paint overlay: a lit, alpha-blended texture drawn over a part's own mesh.
Shader "LiveryStudio/Overlay"
{
    Properties
    {
        _MainTex ("Paint", 2D) = "white" {}
        _Opacity ("Opacity", Range(0, 1)) = 1
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0
        _SpecColor ("Specular colour", Color) = (0.05, 0.05, 0.05, 1)
        _Shininess ("Shininess", Range(0.01, 1)) = 0.3
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Lit ("Lit amount", Range(0, 1)) = 1
        _Brightness ("Brightness", Range(0, 2)) = 1
        _ZWrite ("Depth write", Float) = 1
        _OffsetFactor ("Depth offset factor", Float) = -1
        _OffsetUnits ("Depth offset units", Float) = -1
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+100" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Offset [_OffsetFactor], [_OffsetUnits]
        ZWrite [_ZWrite]
        CGPROGRAM
        #pragma surface surf BlinnPhong alpha:blend vertex:vert finalcolor:fin
        #pragma target 3.0
        sampler2D _MainTex; fixed _Lit; fixed _Brightness; fixed _Opacity; fixed _Cutoff; fixed _Shininess; fixed4 _Tint;
        struct Input { float2 uv_MainTex; float depth; };
        void fin (Input IN, SurfaceOutput o, inout fixed4 color) { color.rgb *= _Brightness; }
        void vert (inout appdata_full v, out Input o) { UNITY_INITIALIZE_OUTPUT(Input, o); o.depth = v.texcoord1.x; }
        void surf (Input IN, inout SurfaceOutput o)
        {
            // uv2.x is the depth across the piece's volume; the picture's rectangle and depth range bound the paint
            clip(0.5 - abs(IN.depth));
            clip(float4(IN.uv_MainTex, 1 - IN.uv_MainTex));
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Tint;
            clip(c.a - _Cutoff - 0.0001);
            o.Albedo = c.rgb * _Lit; o.Emission = c.rgb * (1 - _Lit); o.Alpha = c.a * _Opacity; o.Specular = _Shininess; o.Gloss = 1;
        }
        ENDCG
    }
    Fallback Off
}
