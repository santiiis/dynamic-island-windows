using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>
/// The island's liquid glass: a slab of glass (index 1.5) whose edge is a rounded bevel. Each pixel's ray from the eye
/// is bent by Snell's law at the bevel's surface and meets the desktop's picture a glass's thickness below, so the rim
/// pulls in what lies further inside, the way a thick pane's edge does; red and blue bend a little differently (more so
/// while the island moves fast), the glass lags behind its own motion, and the bevel catches the light of the cursor.
/// Frosted in the middle, clear along the rim. (The widgets keep <see cref="GlassEffect"/>.)
/// </summary>
public sealed class LiquidLensEffect : ShaderEffect
{
    // c0: the picture's size (w, h, DIP), the band round the island, its corner radius
    // c1: the bevel's width, the glass's thickness, the spread of the index between red and blue, saturation
    // c2: the light's place (x, y from the middle: the cursor on the island, else far up and to the left), the
    //     bevel's highlight, the hairline along the rim
    // c3: the tint, thinner along the rim
    // c4: how far the glass lags behind its motion (x, y), the extra colour spread from speed, frost 0…1
    // c5: a bubble beside the island (its middle from the island's, radius; w: how much wider the picture is for it)
    // c6: a drop above it (middle, radius): both fused with the island as liquid is, by a smooth minimum
    private const string Hlsl = @"
sampler2D input : register(s0);
sampler2D clear : register(s1);
float4 geo : register(c0);
float4 lens : register(c1);
float4 light : register(c2);
float4 tint : register(c3);
float4 motion : register(c4);
float4 bubble : register(c5);
float4 drop : register(c6);

float sdBox(float2 p, float2 h, float r)
{
    float2 q = abs(p) - h + r;
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - r;
}

float smin(float a, float b, float k)
{
    float m = saturate(0.5 + 0.5 * (b - a) / k);
    return lerp(b, a, m) - k * m * (1 - m);
}

// the island with its bubble and drop (an unused one sits far away, where it changes nothing)
float sdIsland(float2 p, float2 h, float r)
{
    float d = smin(sdBox(p, h, r), length(p - bubble.xy) - bubble.z, 5);
    return smin(d, length(p - drop.xy) - drop.z, 4);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 size = geo.xy;
    float2 box = size - float2(bubble.w, 0);   // the island's own part of the picture (the bubble's room is on the right)
    float2 p = uv * size - box * 0.5;
    float2 h = box * 0.5 - geo.z;
    float r = geo.w;
    float d = sdIsland(p, h, r);   // < 0 on the glass: the island's own outline (circular corners, as it is drawn)
    float2 e = float2(0.5, 0);
    float2 n = float2(sdIsland(p + e.xy, h, r) - sdIsland(p - e.xy, h, r), sdIsland(p + e.yx, h, r) - sdIsland(p - e.yx, h, r));
    n /= max(length(n), 1e-4);

    // the bevel rises from the rim (s = 0) to the flat top a bevel's width inside (s = 1) as a convex squircle,
    // y = (1 - (1 - s)^4)^(1/4): steep at the rim, flat long before the top; its slope is capped where it stands upright
    float s = saturate(-d / max(lens.x, 1));
    float t = 1 - s;
    float t3 = t * t * t;
    float y = sqrt(sqrt(max(1 - t3 * t, 1e-4)));
    float slope = min(t3 / (y * y * y), 6);
    float3 N = normalize(float3(n * slope, 1));   // towards the eye, leaning outwards on the bevel

    // the eye's ray, straight in, refracted into glass of index 1.5 (red a little less, blue a little more)
    float3 I = float3(0, 0, -1);
    float spread = lens.z * (1 + motion.z);
    float3 tg = refract(I, N, 1 / 1.5);
    float3 tr = refract(I, N, 1 / (1.5 - spread));
    float3 tb = refract(I, N, 1 / (1.5 + spread));
    // where it meets the picture a thickness below; the rim lags the most behind the glass's motion
    float2 lag = motion.xy * t;
    float2 oR = (tr.xy / -tr.z * lens.y + lag) / size;
    float2 oG = (tg.xy / -tg.z * lens.y + lag) / size;
    float2 oB = (tb.xy / -tb.z * lens.y + lag) / size;

    float3 frost = float3(tex2D(input, uv + oR).r, tex2D(input, uv + oG).g, tex2D(input, uv + oB).b);
    float3 sharp = float3(tex2D(clear, uv + oR).r, tex2D(clear, uv + oG).g, tex2D(clear, uv + oB).b);
    float edge = t * t;
    float3 c = lerp(sharp, frost, motion.w * (1 - 0.9 * edge));

    float l = dot(c, float3(0.299, 0.587, 0.114));
    c = lerp(float3(l, l, l), c, lens.w);
    c = lerp(c, tint.rgb, tint.a * (1 - 0.3 * edge));

    // the light comes from where the cursor is, seen from the island's middle, low over the glass: the bevel facing it
    // catches it (a point light inside would light no bevel: they all lean away from it), most of all near the cursor,
    // and the rim's hairline is brighter on that side; a faint sheen right under the cursor
    float2 toLight = light.xy - p;
    float2 dir = light.xy / max(length(light.xy), 1e-3);
    float3 H = normalize(normalize(float3(dir, 0.6)) + float3(0, 0, 1));
    float sigma = max(min(box.x, box.y) * 0.45, 12);
    float near = exp(-dot(toLight, toLight) / (2 * sigma * sigma));
    float spec = pow(saturate(dot(N, H)), 16) * t * (0.35 + 0.65 * near);
    float facing = saturate(dot(n, dir) * 0.6 + 0.4);
    float rim = saturate(1 - abs(d + 1.2) / 1.4);
    c += spec * light.z + rim * facing * light.w + near * light.z * 0.1;
    return float4(c, 1);
}";

    private static PixelShader? _shader;
    private static bool _tried;

    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(LiquidLensEffect), 0);
    public static readonly DependencyProperty ClearProperty = RegisterPixelShaderSamplerProperty("Clear", typeof(LiquidLensEffect), 1);
    public static readonly DependencyProperty GeometryProperty = DependencyProperty.Register(nameof(Geometry), typeof(Point4D), typeof(LiquidLensEffect),
        new UIPropertyMetadata(new Point4D(100, 100, 18, 26), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty LensProperty = DependencyProperty.Register(nameof(Lens), typeof(Point4D), typeof(LiquidLensEffect),
        new UIPropertyMetadata(new Point4D(14, 14, 0.02, 1.3), PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty LightProperty = DependencyProperty.Register(nameof(Light), typeof(Point4D), typeof(LiquidLensEffect),
        new UIPropertyMetadata(new Point4D(-1200, -3800, 0.12, 0.1), PixelShaderConstantCallback(2)));
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(nameof(Tint), typeof(Color), typeof(LiquidLensEffect),
        new UIPropertyMetadata(Colors.Transparent, PixelShaderConstantCallback(3)));
    public static readonly DependencyProperty MotionProperty = DependencyProperty.Register(nameof(Motion), typeof(Point4D), typeof(LiquidLensEffect),
        new UIPropertyMetadata(new Point4D(0, 0, 0, 1), PixelShaderConstantCallback(4)));
    public static readonly DependencyProperty BubbleProperty = DependencyProperty.Register(nameof(Bubble), typeof(Point4D), typeof(LiquidLensEffect),
        new UIPropertyMetadata(None, PixelShaderConstantCallback(5)));
    public static readonly DependencyProperty DropProperty = DependencyProperty.Register(nameof(Drop), typeof(Point4D), typeof(LiquidLensEffect),
        new UIPropertyMetadata(None, PixelShaderConstantCallback(6)));

    /// <summary>No bubble, no drop: far away, with no size.</summary>
    public static readonly Point4D None = new(1e4, 1e4, 0, 0);

    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    /// <summary>The same piece of desktop, barely blurred (what the clear rim shows).</summary>
    public Brush Clear { get => (Brush)GetValue(ClearProperty); set => SetValue(ClearProperty, value); }
    /// <summary>(width, height, band, radius) of the picture the effect is on, in its own units (DIP).</summary>
    public Point4D Geometry { get => (Point4D)GetValue(GeometryProperty); set => SetValue(GeometryProperty, value); }
    /// <summary>(bevel width, glass thickness, index spread red↔blue, saturation).</summary>
    public Point4D Lens { get => (Point4D)GetValue(LensProperty); set => SetValue(LensProperty, value); }
    /// <summary>(light x, light y from the picture's middle, highlight, rim hairline).</summary>
    public Point4D Light { get => (Point4D)GetValue(LightProperty); set => SetValue(LightProperty, value); }
    /// <summary>Colour and strength of the tint over the glass.</summary>
    public Color Tint { get => (Color)GetValue(TintProperty); set => SetValue(TintProperty, value); }
    /// <summary>(lag x, lag y, extra colour spread from speed, frost 0…1).</summary>
    public Point4D Motion { get => (Point4D)GetValue(MotionProperty); set => SetValue(MotionProperty, value); }
    /// <summary>(x, y of its middle from the island's, radius, how much wider the picture is on the right for it), or <see cref="None"/>.</summary>
    public Point4D Bubble { get => (Point4D)GetValue(BubbleProperty); set => SetValue(BubbleProperty, value); }
    /// <summary>(x, y of its middle from the island's, radius, 0), or <see cref="None"/>.</summary>
    public Point4D Drop { get => (Point4D)GetValue(DropProperty); set => SetValue(DropProperty, value); }

    private LiquidLensEffect(PixelShader shader)
    {
        PixelShader = shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(ClearProperty);
        UpdateShaderValue(GeometryProperty);
        UpdateShaderValue(LensProperty);
        UpdateShaderValue(LightProperty);
        UpdateShaderValue(TintProperty);
        UpdateShaderValue(MotionProperty);
        UpdateShaderValue(BubbleProperty);
        UpdateShaderValue(DropProperty);
    }

    /// <summary>null when the shader can't be compiled here (the glass is then bent on the processor).</summary>
    public static LiquidLensEffect? TryCreate()
    {
        if (!_tried)
        {
            _tried = true;
            try
            {
                var ps = new PixelShader();
                ps.SetStreamSource(new MemoryStream(Native.CompileShader(Hlsl, "main", "ps_3_0")));
                _shader = ps;
            }
            catch (Exception e) { Log.Write("liquid lens shader: " + e.Message); }
        }
        return _shader == null ? null : new LiquidLensEffect(_shader);
    }
}
