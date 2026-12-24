Shader "Custom/PhongShader"
{
    Properties
    {
        _Color ("Base Color", Color) = (0.28, 0.62, 0.82, 1.0)
        _AmbientColor ("Ambient Color", Color) = (0.42, 0.48, 0.58, 1.0)
        _SpecularColor ("Specular Color", Color) = (1.0, 1.0, 1.0, 1.0)
        _Ka ("Ambient (Ka)", Range(0, 1)) = 0.35
        _Kd ("Diffuse (Kd)", Range(0, 1)) = 0.85
        _Ks ("Specular (Ks)", Range(0, 1)) = 0.55
        _Shininess ("Shininess", Range(1, 128)) = 36.0
        _FillStrength ("Fill Light Strength", Range(0, 0.5)) = 0.16
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 100

        Pass
        {
            Tags { "LightMode"="ForwardBase" }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            fixed4 _Color;
            fixed4 _AmbientColor;
            fixed4 _SpecularColor;
            float _Ka;
            float _Kd;
            float _Ks;
            float _Shininess;
            float _FillStrength;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 N = normalize(i.worldNormal);
                float3 L = _WorldSpaceLightPos0.w == 0.0
                    ? normalize(_WorldSpaceLightPos0.xyz)
                    : normalize(_WorldSpaceLightPos0.xyz - i.worldPos);
                float3 V = normalize(_WorldSpaceCameraPos - i.worldPos);
                float3 R = reflect(-L, N);

                // 1) Ortam (Ambient) — alt/üst geçiþ için yumuþak yarý-küre faktörü
                float hemi = 0.65 + 0.35 * (N.y * 0.5 + 0.5);
                float3 ambient = _Ka * _AmbientColor.rgb * _Color.rgb * hemi;

                // 2) Daðýnýk (Diffuse - Lambert)
                float diffFactor = max(dot(N, L), 0.0);
                float3 diffuse = _Kd * diffFactor * _LightColor0.rgb * _Color.rgb;

                // 3) Yansýtýcý (Specular - klasik Phong yansýma vektörü)
                float specFactor = diffFactor > 0.0 ? pow(max(dot(R, V), 0.0), _Shininess) : 0.0;
                float3 specular = _Ks * specFactor * _LightColor0.rgb * _SpecularColor.rgb;

                // Arka yüzün tamamen karanlýk kalmamasý için hafif karþý dolgu ýþýðý
                float3 fillDir = normalize(-L + float3(0.0, 0.35, 0.0));
                float fillFactor = max(dot(N, fillDir), 0.0);
                float3 fill = _FillStrength * fillFactor * _Color.rgb;

                float3 finalCol = saturate(ambient + diffuse + fill + specular);
                return fixed4(finalCol, 1.0);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}