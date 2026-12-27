namespace Cubane.App.Views.Office;

/// <summary>Programmes graphiques de la scène (ASCII uniquement).</summary>
internal static class OfficeShaders
{
    // Une seule forme sert a tout : une boite aux aretes arrondies, qui devient sphere ou capsule selon son rayon.
    public const string SolidVertex = """
        in vec3 aCorner;
        in vec3 aNormal;
        in vec4 iRow0;
        in vec4 iRow1;
        in vec4 iRow2;
        in vec4 iSize;
        in vec4 iColor;
        uniform mat4 uView;
        uniform mat4 uLight;
        uniform float uCut;
        out vec3 vWorld;
        out vec3 vNormal;
        out vec4 vColor;
        out vec4 vShadow;
        void main() {
            vec4 local = vec4(aCorner * max(iSize.xyz - vec3(iSize.w), vec3(0.0)) + aNormal * iSize.w, 1.0);
            vec3 world = vec3(dot(iRow0, local), dot(iRow1, local), dot(iRow2, local));
            // Thin posts stop just below the cut, under the wall cap.
            world.y = min(world.y, uCut - (iSize.x < 0.05 ? 0.015 : 0.0));
            vNormal = vec3(dot(iRow0.xyz, aNormal), dot(iRow1.xyz, aNormal), dot(iRow2.xyz, aNormal));
            vWorld = world;
            vColor = iColor;
            vShadow = uLight * vec4(world, 1.0);
            gl_Position = uView * vec4(world, 1.0);
        }
        """;

    public const string SolidFragment = """
        in vec3 vWorld;
        in vec3 vNormal;
        in vec4 vColor;
        in vec4 vShadow;
        uniform vec3 uEye;
        uniform vec3 uSun;
        uniform vec3 uSunColor;
        uniform vec3 uSky;
        uniform vec3 uBounce;
        uniform vec3 uFog;
        uniform float uFogStart;
        uniform float uAlpha;
        uniform sampler2DShadow uShadowMap;
        out vec4 oColor;

        float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }

        float shadow(vec3 n) {
            vec3 p = vShadow.xyz * 0.5 + 0.5;
            if (p.x < 0.0 || p.x > 1.0 || p.y < 0.0 || p.y > 1.0 || p.z > 1.0) return 1.0;
            p.z -= 0.0006 + 0.0016 * (1.0 - max(dot(n, uSun), 0.0));
            float sum = 0.0;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    sum += texture(uShadowMap, vec3(p.xy + vec2(float(x), float(y)) * 0.0009, p.z));
            vec2 edge = min(p.xy, 1.0 - p.xy);
            return mix(1.0, sum / 9.0, smoothstep(0.0, 0.06, min(edge.x, edge.y)));
        }

        void main() {
            vec3 n = normalize(vNormal);
            vec3 base = pow(vColor.rgb, vec3(2.2));
            float glow = max(vColor.a, 0.0);
            float footprint = max(fwidth(vWorld.x), fwidth(vWorld.z));
            if (vColor.a < -1.5) {
                vec2 cell = floor(vWorld.xz / 0.5);
                float tile = mod(cell.x + cell.y, 2.0);
                float grain = hash(floor(vWorld.xz * 60.0)) - 0.5;
                base *= 1.0 + (tile - 0.5) * 0.10 + grain * 0.10 * (1.0 - smoothstep(0.004, 0.02, footprint));
            } else if (vColor.a < -0.5) {
                float row = floor(vWorld.z / 0.19);
                float along = vWorld.x / 1.7 + hash(vec2(row, 3.0));
                float plank = hash(vec2(row, floor(along)));
                vec2 gap = vec2(fract(along) * 1.7, fract(vWorld.z / 0.19) * 0.19);
                float seam = 1.0 - step(0.006, min(gap.x, gap.y));
                float detail = 1.0 - smoothstep(0.004, 0.025, footprint);
                base *= 0.90 + 0.20 * plank;
                base *= 1.0 - 0.35 * seam * detail;
            }
            vec3 toEye = normalize(uEye - vWorld);
            float sun = max(dot(n, uSun), 0.0);
            if (sun > 0.0) sun *= shadow(n);
            float height = smoothstep(-0.05, 0.9, vWorld.y);
            vec3 ambient = mix(uBounce, uSky, n.y * 0.5 + 0.5) * mix(0.80, 1.0, height);
            float rim = pow(1.0 - max(dot(n, toEye), 0.0), 3.0);
            float shine = pow(max(dot(reflect(-uSun, n), toEye), 0.0), 24.0) * 0.10 * sun;
            vec3 lit = base * (ambient + uSunColor * sun) + uSky * rim * 0.05 + uSunColor * shine;
            lit = mix(lit, base * 1.6, min(glow, 1.0));
            float fog = clamp((distance(uEye, vWorld) - uFogStart) / (uFogStart * 1.6), 0.0, 1.0);
            lit = mix(lit, pow(uFog, vec3(2.2)), fog * fog);
            float alpha = uAlpha < 1.0 ? uAlpha + rim * 0.12 : 1.0;
            oColor = vec4(pow(lit, vec3(1.0 / 2.2)), alpha);
        }
        """;

    public const string DepthFragment = "void main() { }";

    public const string PanelVertex = """
        in vec2 aCorner;
        in vec4 iRow0;
        in vec4 iRow1;
        in vec4 iRow2;
        in vec4 iArea;
        uniform mat4 uView;
        out vec2 vUv;
        out vec3 vWorld;
        void main() {
            vec4 local = vec4(aCorner, 0.0, 1.0);
            vWorld = vec3(dot(iRow0, local), dot(iRow1, local), dot(iRow2, local));
            vUv = mix(iArea.xy, iArea.zw, vec2(aCorner.x * 0.5 + 0.5, 0.5 - aCorner.y * 0.5));
            gl_Position = uView * vec4(vWorld, 1.0);
        }
        """;

    public const string PanelFragment = """
        in vec2 vUv;
        in vec3 vWorld;
        uniform sampler2D uAtlas;
        uniform vec3 uFog;
        uniform vec3 uEye;
        uniform float uFogStart;
        out vec4 oColor;
        void main() {
            float fog = clamp((distance(uEye, vWorld) - uFogStart) / (uFogStart * 1.6), 0.0, 1.0);
            oColor = vec4(mix(texture(uAtlas, vUv).rgb, uFog, fog * fog), 1.0);
        }
        """;

    public const string CopyVertex = """
        out vec2 vUv;
        void main() {
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
            vUv = p;
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    public const string CopyFragment = """
        in vec2 vUv;
        uniform sampler2D uScene;
        out vec4 oColor;
        void main() {
            vec3 c = texture(uScene, vUv).rgb;
            vec2 d = vUv - 0.5;
            oColor = vec4(c * (1.0 - dot(d, d) * 0.22), 1.0);
        }
        """;
}
