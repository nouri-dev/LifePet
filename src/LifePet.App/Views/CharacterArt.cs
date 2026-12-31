using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using LifePet.Core;

namespace LifePet.App.Views;

/// <summary>
/// Desktop character renderer. Lux uses painted sprite art: a layered
/// rig (hat/head/body/arms/lanterns/feet-hem, pivots in
/// assets/characters/lux/rig.json) animated part by part for idle/walk
/// with eased pendulum keyframes (lantern swing + float, hat lag,
/// robe sway/skew, arm counter-swing),
/// plus pose sprites for work/sleep/happy/hungry/sick/critical/dead.
/// Pixel/Bolt/Ember use the same painted technology since v0.3.0:
/// 12 pose frames plus a layered idle rig (tail/body/feet/arms/
/// head/accessory) animated around rig.json pivots. Vector drawing
/// remains only as a missing-asset fallback; see docs/characters-fa.md.
/// Canvas is 180x200, ground line at y=188, center x=90.
/// </summary>
public static class CharacterArt
{
    public const double Width = 180;
    public const double Height = 200;

    /// <summary>Lux ability levels computed by Core (v0.3.2); this
    /// shell only renders them. Null = calm defaults.</summary>
    public sealed record LuxArt(
        double LanternLevel = 0.65, bool LanternPulse = false,
        string HatMood = "calm", bool SovereignLock = false,
        double StarBrightness = 0.25, int StarLevel = 0)
    {
        public static LuxArt FromState(PetState state) => new(
            state.LuxLanternLevel, state.LuxLanternPulse,
            state.LuxHatMood, state.LuxSovereignLock,
            state.LuxStarCoreBrightness, state.LuxStarCoreLevel);
    }

    public static Canvas Build(
        string characterId, PetCondition condition, PetVisualState visual,
        double eyeScaleY, bool pawUp, bool sparkles = false,
        LuxArt? lux = null)
    {
        var canvas = new Canvas { Width = Width, Height = Height, Opacity = 1 };
        var mood = new Mood(condition, visual, eyeScaleY, pawUp,
            lux ?? new LuxArt());
        // Contact shadow under every character.
        Add(canvas, Ellipse(90, 190, 52, 9, Brush("#33000000")));
        switch (CharacterRegistry.Find(characterId).Id)
        {
            case "lux": DrawLuxSprite(canvas, mood); break;
            case "bolt":
                DrawSpritePack(canvas, "bolt", mood,
                    () => DrawBolt(canvas, mood)); break;
            case "ember":
                DrawSpritePack(canvas, "ember", mood,
                    () => DrawEmber(canvas, mood)); break;
            default:
                DrawSpritePack(canvas, "pixel", mood,
                    () => DrawPixel(canvas, mood)); break;
        }
        if (CharacterRegistry.Find(characterId).Id == "lux")
        {
            DrawStarCoreGlow(canvas, mood.Lux);
            if (mood.Lux.SovereignLock) DrawSovereignSeal(canvas);
        }
        if (sparkles && CharacterRegistry.Find(characterId).Id == "lux")
            DrawSparkles(canvas);
        if (condition == PetCondition.Dead)
            Add(canvas, Text("✚", 138, 8, 20, "#8A8A8A"));
        else if (visual == PetVisualState.Sleepy)
            Add(canvas, Text("💤", 132, 4, 20, "#5B7DB1"));
        else if (condition is PetCondition.Sick or PetCondition.Critical)
            Add(canvas, Text("✚", 140, 10, 18, "#C0392B"));
        return canvas;
    }

    /// <summary>Star-core crescent clasp glow: radius/alpha step with
    /// the Core brightness (progress up, critical dim).</summary>
    private static void DrawStarCoreGlow(Canvas c, LuxArt lux)
    {
        var r = 7 + 15 * lux.StarBrightness;
        var glow = Ellipse(90, 108, r, r,
            Brush($"#{((int)(170 * lux.StarBrightness)):X2}F5C542"));
        Bob(glow, 1.6, 1.5);
        Add(c, glow);
    }

    /// <summary>Sovereign-lock seal: gold/teal crescent ring around
    /// Lux while he holds a distraction lock (Core flag).</summary>
    private static void DrawSovereignSeal(Canvas c)
    {
        foreach (var (r, color, width) in new[]
                 { (86.0, "#B3F5C542", 3.0), (76.0, "#8C17BEBB", 2.4) })
        {
            var ring = new Ellipse
            {
                Width = r * 2, Height = r * 2.12,
                Stroke = Brush(color), StrokeThickness = width,
                Fill = Brushes.Transparent,
            };
            Canvas.SetLeft(ring, 90 - r);
            Canvas.SetTop(ring, 102 - r * 1.06);
            Add(c, ring);
        }
        Add(c, Text("☾", 80, -6, 24, "#F5C542"));
        foreach (var (x, y) in new[]
                 { (6.0, 96.0), (162.0, 96.0), (24.0, 168.0), (146.0, 168.0) })
            Add(c, Path(
                $"M {x},{y - 8} Q {x + 1.6},{y - 1.6} {x + 8},{y} " +
                $"Q {x + 1.6},{y + 1.6} {x},{y + 8} " +
                $"Q {x - 1.6},{y + 1.6} {x - 8},{y} " +
                $"Q {x - 1.6},{y - 1.6} {x},{y - 8} Z",
                Brush("#E6F5C542")));
    }

    /// <summary>Lux's magic sparkles: gold/cyan star bursts and light
    /// motes around the mage (whistle, commit celebration, mischief).</summary>
    private static void DrawSparkles(Canvas c)
    {
        var spots = new[]
        {
            (26.0, 40.0, 13.0), (154.0, 34.0, 15.0), (16.0, 104.0, 10.0),
            (164.0, 112.0, 11.0), (44.0, 150.0, 9.0), (140.0, 158.0, 10.0),
            (90.0, 8.0, 12.0), (62.0, 22.0, 8.0), (122.0, 20.0, 8.0),
        };
        foreach (var (x, y, r) in spots)
        {
            var star = Path(
                $"M {x},{y - r} Q {x + r * 0.18},{y - r * 0.18} {x + r},{y} " +
                $"Q {x + r * 0.18},{y + r * 0.18} {x},{y + r} " +
                $"Q {x - r * 0.18},{y + r * 0.18} {x - r},{y} " +
                $"Q {x - r * 0.18},{y - r * 0.18} {x},{y - r} Z",
                Brush("#F5C542"));
            Bob(star, 4, 0.7 + r / 30.0);
            Add(c, star);
            Add(c, Ellipse(x, y, r * 0.22, r * 0.22, Brush("#FFF3C4")));
        }
        foreach (var (x, y) in new[] { (36.0, 76.0), (148.0, 70.0), (90.0, 170.0) })
            Add(c, Ellipse(x, y, 16, 16, Brush("#3317BEBB")));
    }

    private sealed record Mood(
        PetCondition Condition, PetVisualState Visual,
        double EyeScaleY, bool PawUp, LuxArt Lux)
    {
        public bool Dead => Condition == PetCondition.Dead;
        public bool Sick => Condition is PetCondition.Sick or PetCondition.Critical;
        public bool Hungry => Condition == PetCondition.Hungry;
        public bool Working => Visual == PetVisualState.Working && !Sick && !Dead;
        public bool Sleepy => Visual == PetVisualState.Sleepy && !Dead;
        /// <summary>0 = vivid, 1 = fully gray (sick/dead desaturation).</summary>
        public double Gray => Dead ? 0.85 : Sick ? 0.45 : Hungry ? 0.15 : 0;
    }

    // ------------------------------------------------------------ Pixel
    // Sprout cat: fur tufts, leaf sprout, striped tail, whiskers, paw pads.

    private static void DrawPixel(Canvas c, Mood m)
    {
        var fur = Grad(Mix("#7ED957", m.Gray), Mix("#3FA34D", m.Gray));
        var furDark = Brush(Mix("#2F7D3B", m.Gray));
        var cream = Brush(Mix("#EAF7D2", m.Gray));
        var outline = Pen("#1E3A24", 2.4);

        // Striped tail curling up on the right, swaying.
        var tail = new Canvas();
        Add(tail, Path("M 138,168 Q 172,150 168,108 Q 166,88 150,84 Q 140,96 146,116 Q 150,140 128,152 Z",
            fur, outline));
        Add(tail, Path("M 146,96 Q 158,92 166,100", null, Pen(Mix("#2F7D3B", m.Gray), 5)));
        Add(tail, Path("M 148,120 Q 160,116 167,124", null, Pen(Mix("#2F7D3B", m.Gray), 5)));
        Add(tail, Ellipse(152, 88, 10, 8, cream));
        Sway(tail, 90, 170, 4, 1.6);
        Add(c, tail);

        // Ears with inner ear + fur tufts.
        foreach (var side in new[] { -1, 1 })
        {
            var cx = 90 + side * 40;
            Add(c, Poly(new[]
            {
                new Point(cx - side * 20, 66), new Point(cx + side * 2, 18),
                new Point(cx + side * 24, 60), new Point(cx + side * 10, 52),
                new Point(cx + side * 16, 66),
            }, fur, outline));
            Add(c, Poly(new[]
            {
                new Point(cx - side * 6, 58), new Point(cx + side * 3, 32),
                new Point(cx + side * 13, 54),
            }, Brush(Mix("#FFB3C1", m.Gray))));
        }

        // Body + head (one chubby shape) with belly pattern.
        Add(c, Ellipse(90, 118, 62, 66, fur, outline));
        Add(c, Ellipse(90, 146, 36, 34, cream));
        Add(c, Ellipse(90, 140, 22, 20, Brush(Mix("#D8F0B8", m.Gray))));
        // Forehead stripes + cheek fur tufts.
        foreach (var dx in new[] { -16, 0, 16 })
            Add(c, Path($"M {90 + dx},52 Q {90 + dx + 3},62 {90 + dx},70",
                null, Pen(Mix("#2F7D3B", m.Gray), 4)));
        foreach (var side in new[] { -1, 1 })
            Add(c, Poly(new[]
            {
                new Point(90 + side * 58, 104), new Point(90 + side * 74, 112),
                new Point(90 + side * 58, 120), new Point(90 + side * 70, 128),
                new Point(90 + side * 54, 132),
            }, fur, outline));

        // Leaf sprout (signature), gently bobbing.
        var sprout = new Canvas();
        Add(sprout, Path("M 90,54 Q 90,40 96,32", null, Pen("#2F7D3B", 3.4)));
        Add(sprout, Path("M 96,32 Q 116,18 124,30 Q 112,44 96,32 Z",
            Brush(Mix("#4CC94C", m.Gray)), Pen("#1E3A24", 1.8)));
        Add(sprout, Path("M 94,34 Q 78,18 68,28 Q 78,44 94,34 Z",
            Brush(Mix("#7ED957", m.Gray)), Pen("#1E3A24", 1.8)));
        Bob(sprout, 3, 1.3);
        Add(c, sprout);

        // Face.
        Add(c, Ellipse(48, 112, 11, 7, Brush("#66FF8FA3")));
        Add(c, Ellipse(132, 112, 11, 7, Brush("#66FF8FA3")));
        Eyes(c, m, 66, 114, 96, "#14202A", m.Working);
        Add(c, Poly(new[] { new Point(84, 108), new Point(96, 108), new Point(90, 115) },
            Brush(Mix("#FF7D9C", m.Gray)), Pen("#1E3A24", 1.4)));
        Mouth(c, m, 90, 118, "#14202A", catMouth: true);
        // Whiskers.
        foreach (var side in new[] { -1, 1 })
            for (var i = 0; i < 3; i++)
                Add(c, Path(
                    $"M {90 + side * 30},{106 + i * 7} Q {90 + side * 52},{102 + i * 8} {90 + side * 66},{98 + i * 10}",
                    null, Pen("#1E3A24", 1.6)));

        // Feet with paw pads + typing paw while working.
        foreach (var side in new[] { -1, 1 })
        {
            Add(c, Ellipse(90 + side * 34, 182, 20, 10, fur, outline));
            Add(c, Ellipse(90 + side * 34, 184, 7, 4, Brush(Mix("#FFB3C1", m.Gray))));
            foreach (var toe in new[] { -9, 0, 9 })
                Add(c, Ellipse(90 + side * 34 + toe, 178, 3.2, 2.6,
                    Brush(Mix("#FFB3C1", m.Gray))));
        }
        if (m.Working)
            Add(c, Ellipse(90, m.PawUp ? 152 : 160, 20, 11, fur, outline));
    }


    // ------------------------------------------------------- Lux sprite
    // Painted frames + layered rig cut from the approved concept sheet
    // (tools/asset_pipeline). Rig layers are 512x512 with pivots in
    // rig.json; here they are scaled to the 180x200 canvas (factor
    // 0.359, baseline y=188) and animated around their pivots:
    // breathing body, hat lag/tilt, lantern float+swing, arm swing,
    // head tilt. Pose sprites cover special states.

    private const double SpriteScale = 184.0 / 512.0;
    private const double SpriteX = -2;
    private const double SpriteY = 188 - 492 * SpriteScale;

    // Decoded once, reused by every rebuild. The art is rebuilt on
    // every blink / sparkle toggle / whistle; creating a fresh
    // BitmapImage each time with the default OnDemand cache let WPF
    // show not-yet-decoded (blank) layers, so after a whistle Lux
    // could turn invisible with only vector bits (the eyes) left
    // (v0.0.10 bug). OnLoad decodes synchronously before Freeze.
    private static readonly Dictionary<string, BitmapImage?> LuxImageCache = new();

    private static BitmapImage? LuxImage(string relative)
    {
        if (LuxImageCache.TryGetValue(relative, out var cached))
            return cached;
        BitmapImage? image;
        try
        {
            image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(
                $"pack://application:,,,/LifePet.App;component/Assets/Characters/Lux/{relative}",
                UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
        }
        catch
        {
            image = null; // missing asset -> vector fallback
        }
        LuxImageCache[relative] = image;
        return image;
    }

    private static Image? LuxLayer(string relative)
    {
        var source = LuxImage(relative);
        if (source is null) return null;
        var image = new Image
        {
            Source = source,
            Opacity = 1,
            Visibility = Visibility.Visible,
            Width = 512 * SpriteScale,
            Height = 512 * SpriteScale,
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(image, SpriteX);
        Canvas.SetTop(image, SpriteY);
        return image;
    }

    private static Point Pivot(double x, double y) =>
        new(SpriteX + x * SpriteScale, SpriteY + y * SpriteScale);

    /// <summary>Eased pendulum around a pivot: keyframed swing through
    /// center with sine easing (fast through the middle, soft at the
    /// extremes, like a real hanging lantern), plus optional vertical
    /// float and robe skew. Phase offsets create the lag between head,
    /// hat, arms and lanterns.</summary>
    private static void SwayAround(
        UIElement element, Point pivot, double degrees, double seconds,
        double phase = 0, double floatPx = 0, double skewDegrees = 0,
        double lidScaleY = 0, Point lidPivot = default)
    {
        var rotate = new RotateTransform(0, pivot.X, pivot.Y);
        var group = new TransformGroup();
        // Painted eyelids (Pixel/Ember): reveal downward from the
        // eye-top pivot first, then ride the head sway, so the lid
        // can never detach from the eyes while the head tilts.
        if (lidScaleY > 0)
            group.Children.Add(new ScaleTransform(
                1, lidScaleY, lidPivot.X, lidPivot.Y));
        group.Children.Add(rotate);
        var duration = TimeSpan.FromSeconds(seconds * 2);
        var swing = new DoubleAnimationUsingKeyFrames
        {
            Duration = duration,
            RepeatBehavior = RepeatBehavior.Forever,
            BeginTime = TimeSpan.FromSeconds(-phase),
        };
        foreach (var (fraction, angle) in new[]
                 { (0.0, -degrees), (0.25, 0.0), (0.5, degrees), (0.75, 0.0), (1.0, -degrees) })
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(angle,
                KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds * 2 * fraction)),
                new SineEase { EasingMode = EasingMode.EaseInOut }));
        rotate.BeginAnimation(RotateTransform.AngleProperty, swing);
        if (floatPx > 0)
        {
            var translate = new TranslateTransform();
            group.Children.Add(translate);
            translate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(0, -floatPx, TimeSpan.FromSeconds(seconds))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                    BeginTime = TimeSpan.FromSeconds(-phase),
                });
        }
        if (skewDegrees > 0)
        {
            var skew = new SkewTransform(0, 0, pivot.X, pivot.Y);
            group.Children.Add(skew);
            skew.BeginAnimation(SkewTransform.AngleXProperty,
                new DoubleAnimation(-skewDegrees, skewDegrees,
                    TimeSpan.FromSeconds(seconds))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                    BeginTime = TimeSpan.FromSeconds(-phase),
                });
        }
        element.RenderTransform = group;
    }

    private static void DrawLuxSprite(Canvas c, Mood m)
    {
        string? pose = m.Lux.SovereignLock ? "lock.png"
            : m.Dead ? "dead.png"
            : m.Condition == PetCondition.Critical ? "critical.png"
            : m.Condition == PetCondition.Sick ? "sick.png"
            : m.Hungry ? "hungry.png"
            : m.Sleepy ? "sleep.png"
            : m.Working ? "work.png"
            : null;
        if (pose is not null)
        {
            var poseImage = LuxLayer(pose);
            if (poseImage is not null)
            {
                if (m.Sleepy) Bob(poseImage, 2, 2.6); // slow breathing
                else if (m.Working) Bob(poseImage, 1.2, 0.28); // typing bob
                Add(c, poseImage);
                return;
            }
            DrawLux(c, m); // vector fallback
            return;
        }

        // Lantern halos behind the rig: size/alpha from Core level,
        // pulsing only while real work runs.
        foreach (var lx in new[] { 24.0, 156.0 })
        {
            var r = 16 + 26 * m.Lux.LanternLevel;
            var halo = Ellipse(lx, 74, r, r * 1.15,
                Brush($"#{((int)(120 * m.Lux.LanternLevel)):X2}17BEBB"));
            if (m.Lux.LanternPulse) Bob(halo, 3.2, 0.55);
            else Bob(halo, 2.0, 1.8);
            Add(c, halo);
        }
        // Idle/walk: layered rig, parts move around their pivots.
        var layers = new (string File, double PivotX, double PivotY,
            double Degrees, double Seconds, double Phase,
            double FloatPx, double Skew)[]
        {
            // Lanterns: pendulum swing + float, counter-phase to arms.
            ("Rig/lantern-left.png", 142, 148, 4.5, 1.7, 0.45, 3.2, 0),
            ("Rig/lantern-right.png", 366, 182, 4.5, 1.9, 1.25, 3.2, 0),
            // Robe: gentle sway + skew so the hem trails the body.
            ("Rig/body.png", 256, 492, 0.7, 1.6, 0, 0, 0.5),
            ("Rig/feet-hem.png", 256, 468, 0.5, 1.6, 0.55, 0, 0.8),
            // Arms counter-swing (v0.3.1: gentler, joints stay covered).
            ("Rig/arm-left.png", 208, 272, 2.5, 0.85, 0, 0, 0),
            ("Rig/arm-right.png", 318, 272, 2.5, 0.85, 0.85, 0, 0),
            ("Rig/head.png", 256, 228, 1.4, 2.4, 0.3, 0, 0),
            // Hat magic (Core mood): droop handled after sway below,
            // focused = still/serious, joyful = lively bounce.
            ("Rig/hat.png", 256, 142,
                m.Lux.HatMood switch
                {
                    "focused" => 0.7, "joyful" => 5.5, "droop" => 0.8,
                    _ => 2.6,
                },
                m.Lux.HatMood == "joyful" ? 0.55 : 2.4, 1.05,
                m.Lux.HatMood == "joyful" ? 3.0 : 0, 0),
        };
        // All-or-nothing: resolve every layer before adding any, so a
        // missing file can never leave a partial, half-invisible Lux.
        var resolved = new List<(Image Layer, double Px, double Py,
            double Degrees, double Seconds, double Phase,
            double FloatPx, double Skew)>();
        foreach (var (file, px, py, degrees, seconds, phase, floatPx, skew) in layers)
        {
            var layer = LuxLayer(file);
            if (layer is null)
            {
                DrawLux(c, m); // vector fallback
                return;
            }
            resolved.Add((layer, px, py, degrees, seconds, phase, floatPx, skew));
        }
        foreach (var (layer, px, py, degrees, seconds, phase, floatPx, skew) in resolved)
        {
            SwayAround(layer, Pivot(px, py), degrees, seconds, phase, floatPx, skew);
            Add(c, layer);
        }
        if (m.Lux.HatMood == "droop")
        {
            // Sleepy hat sinks and tilts over the skull (no separation:
            // rotation stays around the hat pivot).
            var hat = resolved[^1].Layer;
            var pivot = Pivot(256, 142);
            var group = new TransformGroup();
            group.Children.Add(new RotateTransform(-9, pivot.X, pivot.Y));
            group.Children.Add(new TranslateTransform(0, 3));
            hat.RenderTransform = group;
        }
    }

    // ------------------------------------------- Pixel/Bolt/Ember rig
    // Layered painted rigs cut from each character's idle frame
    // (tools/asset_pipeline/extract_character_sheets.py). Pivots are
    // the rig.json values; animation mirrors the Godot shell: tail/
    // hover sway, breathing body, counter-swinging arms, head tilt,
    // accessory lag (sprout / antenna orb / leaf scarf).

    private static readonly Dictionary<string, BitmapImage?> SpriteCache = new();

    private static BitmapImage? SpriteImage(string character, string relative)
    {
        var key = character + "/" + relative;
        if (SpriteCache.TryGetValue(key, out var cached)) return cached;
        BitmapImage? image;
        try
        {
            var folder = char.ToUpperInvariant(character[0]) + character[1..];
            image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(
                $"pack://application:,,,/LifePet.App;component/Assets/Characters/{folder}/{relative}",
                UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
        }
        catch
        {
            image = null; // missing asset -> vector fallback
        }
        SpriteCache[key] = image;
        return image;
    }

    private static Image? SpriteLayer(string character, string relative)
    {
        var source = SpriteImage(character, relative);
        if (source is null) return null;
        var image = new Image
        {
            Source = source,
            Opacity = 1,
            Visibility = Visibility.Visible,
            Width = 512 * SpriteScale,
            Height = 512 * SpriteScale,
            Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(image, SpriteX);
        Canvas.SetTop(image, SpriteY);
        return image;
    }

    private static readonly Dictionary<string,
        (string File, double Px, double Py, double Degrees, double Seconds,
         double Phase, double FloatPx, double Skew)[]> RigLayers = new()
    {
        ["pixel"] = new[]
        {
            ("Rig/tail.png", 335.0, 445.0, 3.5, 1.5, 0.4, 0.0, 0.0),
            ("Rig/body.png", 256.0, 492.0, 0.7, 1.6, 0.0, 0.0, 0.8),
            ("Rig/feet.png", 232.0, 458.0, 0.0, 0.85, 0.2, 0.0, 0.0),
            ("Rig/arm-left.png", 168.0, 318.0, 2.0, 0.85, 0.0, 0.0, 0.0),
            ("Rig/arm-right.png", 312.0, 318.0, 2.0, 0.85, 0.85, 0.0, 0.0),
            ("Rig/head.png", 225.0, 292.0, 1.4, 2.4, 0.3, 0.0, 0.0),
            ("Rig/eyelids.png", 225.0, 292.0, 1.4, 2.4, 0.3, 0.0, 0.0),
            ("Rig/accessory.png", 230.0, 122.0, 4.2, 1.4, 0.7, 1.6, 0.0),
        },
        ["bolt"] = new[]
        {
            ("Rig/tail.png", 256.0, 458.0, 2.4, 1.8, 0.3, 2.2, 0.0),
            ("Rig/body.png", 256.0, 492.0, 0.7, 1.7, 0.0, 1.4, 0.6),
            ("Rig/feet.png", 256.0, 452.0, 0.0, 1.8, 0.6, 2.2, 0.0),
            ("Rig/arm-left.png", 172.0, 335.0, 2.0, 0.85, 0.0, 0.0, 0.0),
            ("Rig/arm-right.png", 342.0, 335.0, 2.0, 0.85, 0.85, 0.0, 0.0),
            ("Rig/head.png", 256.0, 318.0, 1.4, 2.4, 0.3, 0.0, 0.0),
            ("Rig/accessory.png", 256.0, 120.0, 4.0, 1.5, 0.7, 1.8, 0.0),
        },
        ["ember"] = new[]
        {
            // Gentler, outward-biased tail swing: the tip must not
            // dip under the hind paw (v0.3.2 fix, mirrors Godot).
            ("Rig/tail.png", 350.0, 420.0, 2.2, 1.5, 0.4, 0.0, 0.0),
            ("Rig/body.png", 256.0, 492.0, 0.7, 1.6, 0.0, 0.0, 0.8),
            ("Rig/feet.png", 248.0, 458.0, 0.0, 0.85, 0.2, 0.0, 0.0),
            ("Rig/arm-left.png", 178.0, 365.0, 1.6, 0.85, 0.0, 0.0, 0.0),
            ("Rig/arm-right.png", 292.0, 365.0, 1.6, 0.85, 0.85, 0.0, 0.0),
            // Gentler head tilt and a scarf collar that rides the
            // body's exact sway (same pivot/degrees/phase/skew):
            // the enlarged scarf hides the neck junction and must
            // never lag away from it (v0.3.2, mirrors Godot).
            ("Rig/head.png", 232.0, 305.0, 0.7, 2.4, 0.3, 0.0, 0.0),
            ("Rig/eyelids.png", 232.0, 305.0, 0.7, 2.4, 0.3, 0.0, 0.0),
            ("Rig/accessory.png", 256.0, 492.0, 0.7, 1.6, 0.0, 0.0, 0.8),
        },
    };

    private static void DrawSpritePack(
        Canvas c, string character, Mood m, Action fallback)
    {
        string? pose = m.Dead ? "dead.png"
            : m.Condition == PetCondition.Critical ? "critical.png"
            : m.Condition == PetCondition.Sick ? "sick.png"
            : m.Hungry ? "hungry.png"
            : m.Sleepy ? "sleep.png"
            : m.Working ? "work.png"
            : null;
        if (pose is not null)
        {
            var poseImage = SpriteLayer(character, pose);
            if (poseImage is not null)
            {
                if (m.Sleepy) Bob(poseImage, 2, 2.6);
                else if (m.Working) Bob(poseImage, 1.2, 0.28);
                Add(c, poseImage);
                return;
            }
            fallback();
            return;
        }
        // All-or-nothing layers, same rule as Lux (v0.0.10 lesson).
        var resolved = new List<(Image Layer, string File, double Px,
            double Py, double Degrees, double Seconds, double Phase,
            double FloatPx, double Skew)>();
        foreach (var spec in RigLayers[character])
        {
            var layer = SpriteLayer(character, spec.File);
            if (layer is null)
            {
                fallback();
                return;
            }
            resolved.Add((layer, spec.File, spec.Px, spec.Py, spec.Degrees,
                spec.Seconds, spec.Phase, spec.FloatPx, spec.Skew));
        }
        // Blink amount from the view-model eye scale: 1 = open,
        // 0.55 = half, 0.1 = fully closed (fast close, hold, open).
        var blinkAmount = Math.Clamp((1 - m.EyeScaleY) / 0.9, 0, 1);
        foreach (var (layer, file, px, py, degrees, seconds, phase,
                      floatPx, skew) in resolved)
        {
            var isLids = file.Contains("eyelids");
            if (isLids && blinkAmount < 0.02) continue;
            if (isLids)
            {
                var lidPivot = character == "ember"
                    ? Pivot(176, 196) : Pivot(216, 193);
                SwayAround(layer, Pivot(px, py), degrees, seconds, phase,
                    floatPx, skew, Math.Max(blinkAmount, 0.001), lidPivot);
            }
            else
            {
                SwayAround(layer, Pivot(px, py), degrees, seconds, phase,
                    floatPx, skew);
            }
            Add(c, layer);
        }
    }


    // --------------------------------------------------- Lux (vector)
    // Original LifePet design: friendly white skull with a thin gold
    // forehead crack, amber glowing eyes, crescent-moon hairpin, bent
    // deep-violet wizard hat with teal band and gold star charms,
    // teal/violet robe with silver star-moon trim and crescent clasp,
    // two floating cyan paper lanterns, skeletal hands. Proportions
    // follow the original 360 turnaround reference (front view here;
    // back view with crescent emblem is drawn in the Godot house).

    private static void DrawLux(Canvas c, Mood m)
    {
        var robe = Grad(Mix("#6D3BC2", m.Gray), Mix("#3A1C74", m.Gray));
        var robeDark = Brush(Mix("#2E1660", m.Gray));
        var teal = Brush(Mix("#0E7C86", m.Gray));
        var silver = Brush(Mix("#C9D4E8", m.Gray));
        var gold = Brush(Mix("#E8B93C", m.Gray));
        var bone = Grad(Mix("#FFFFFF", m.Gray), Mix("#E4DCC8", m.Gray));
        var outline = Pen("#241243", 2.4);

        // Floating paper lanterns (glow while working), behind sleeves.
        foreach (var side in new[] { -1, 1 })
        {
            var lantern = new Canvas();
            var lx = 90 + side * 66;
            if (m.Working)
                Add(lantern, Ellipse(lx, 92, 26, 30, Brush("#4017BEBB")));
            Add(lantern, Path(
                $"M {lx - 11},76 Q {lx},70 {lx + 11},76 L {lx + 13},104 " +
                $"Q {lx},110 {lx - 13},104 Z",
                Grad(Mix("#E8FBFF", m.Gray), Mix("#9FE8F2", m.Gray)), outline));
            Add(lantern, Path($"M {lx - 12},84 Q {lx},88 {lx + 12},84",
                null, Pen(Mix("#17BEBB", m.Gray), 2)));
            Add(lantern, Path($"M {lx - 12},96 Q {lx},100 {lx + 12},96",
                null, Pen(Mix("#17BEBB", m.Gray), 2)));
            Add(lantern, Ellipse(lx, 90, 5, 8, Brush(Mix("#FFF3C4", m.Gray))));
            Add(lantern, Path($"M {lx},72 L {lx},64", null, Pen("#241243", 2)));
            Add(lantern, Path($"M {lx},108 L {lx},116", null, Pen("#241243", 2)));
            Add(lantern, Star(lx, 122, 6, gold));
            Bob(lantern, m.Working ? 6 : 3.5, 1.2 + (side > 0 ? 0.3 : 0));
            Add(c, lantern);
        }

        // Robe: violet outer with teal inner panel, silver star-moon trim.
        Add(c, Path("M 50,96 Q 90,80 130,96 L 144,182 Q 90,194 36,182 Z", robe, outline));
        Add(c, Path("M 72,104 Q 90,96 108,104 L 118,184 Q 90,190 62,184 Z", teal, outline));
        Add(c, Path("M 40,176 Q 90,188 140,176", null, Pen(Mix("#C9D4E8", m.Gray), 3.4)));
        foreach (var (sx, sy, sr) in new[]
                 { (58.0, 150.0, 6.0), (124.0, 142.0, 7.0), (90.0, 168.0, 6.0),
                   (66.0, 122.0, 5.0), (116.0, 120.0, 5.0) })
            Add(c, Star(sx, sy, sr, silver));
        Add(c, Crescent(108, 162, 8, silver, Mix("#0E7C86", m.Gray)));
        // Crescent clasp at the chest (star core).
        if (m.Working)
            Add(c, Ellipse(90, 108, 16, 16, Brush("#59FFC53D")));
        Add(c, Crescent(90, 108, 11, gold, Mix("#6D3BC2", m.Gray)));
        Add(c, Star(102, 100, 5, gold));

        // Wide sleeves with silver cuffs + skeletal hands.
        foreach (var side in new[] { -1, 1 })
        {
            var handY = m.Working ? (m.PawUp ? 138 : 146) : 150;
            Add(c, Path(
                $"M {90 + side * 34},98 Q {90 + side * 64},106 {90 + side * 60},142 " +
                $"Q {90 + side * 44},152 {90 + side * 36},140 Z", robe, outline));
            Add(c, Ellipse(90 + side * 52, 142, 12, 9, null,
                Pen(Mix("#C9D4E8", m.Gray), 3.6)));
            SkeletalHand(c, 90 + side * 52, handY, side, m);
        }

        // Friendly round skull.
        Add(c, Path(
            "M 54,68 Q 54,30 90,28 Q 126,30 126,68 Q 126,90 112,98 L 106,110 " +
            "Q 90,117 74, 110 L 68,98 Q 54,90 54,68 Z", bone, outline));
        Add(c, Ellipse(72, 46, 18, 12, Brush("#40FFFFFF")));
        // Thin gold forehead crack (signature).
        Add(c, Path("M 76,34 L 80,44 L 75,52 L 79,60",
            null, Pen(Mix("#D9A62E", m.Gray), 2)));
        // Crescent-moon hairpin on his left side.
        Add(c, Crescent(118, 56, 9, gold, Mix("#FFFFFF", m.Gray)));
        Add(c, Star(124, 68, 4.5, gold));
        // Big round eye sockets with amber glow.
        foreach (var side in new[] { -1, 1 })
        {
            var ex = 90 + side * 18;
            Add(c, Ellipse(ex, 68, 13, 15, Brush("#1E1430")));
            if (!m.Dead && m.EyeScaleY > 0.3)
            {
                if (m.Working)
                    Add(c, Ellipse(ex, 68, 10, 11, Brush("#59FFB03A")));
                Add(c, Ellipse(ex, 68, 6.5, 7.5,
                    Grad(Mix("#FFD166", m.Gray), Mix("#E07B00", m.Gray))));
                Add(c, Ellipse(ex - 2, 65, 2, 2, Brush("#FFFFFF")));
            }
            else
            {
                Add(c, Path($"M {ex - 8},70 Q {ex},75 {ex + 8},70",
                    null, Pen("#5A4A72", 2.8)));
            }
        }
        // Small nose cavity + friendly toothy smile.
        Add(c, Poly(new[] { new Point(90, 80), new Point(86, 89), new Point(94, 89) },
            Brush("#1E1430")));
        var grin = m.Dead || m.Sick ? 0 : m.Hungry ? 2 : 5;
        Add(c, Path($"M 74,96 Q 90,{102 + grin} 106,96 L 104,106 Q 90,111 76,106 Z",
            Brush("#3A2A52"), outline));
        for (var i = 0; i < 5; i++)
        {
            var tx = 79 + i * 4.8;
            Add(c, Rect(tx, 97 + Math.Sin(i / 4.0 * Math.PI) * grin * 0.4, 4, 6,
                Brush(Mix("#FFFFFF", m.Gray))));
        }
        // Cheek blush.
        Add(c, Ellipse(60, 88, 8, 5, Brush("#40FFB3C1")));
        Add(c, Ellipse(120, 88, 8, 5, Brush("#40FFB3C1")));

        // Bent violet wizard hat: drooping tip, teal band, star charms.
        var hat = new Canvas();
        Add(hat, Path(
            "M 52,44 Q 58,10 92,4 Q 128,0 146,22 Q 154,34 142,36 " +
            "Q 130,26 118,30 Q 128,40 126,46 Q 90,56 52,44 Z",
            Grad(Mix("#7A45D6", m.Gray), Mix("#45207F", m.Gray)), outline));
        Add(hat, Path("M 56,36 Q 90,48 124,38 L 125,46 Q 90,56 55,45 Z", teal));
        Add(hat, Star(104, 40, 7, gold));
        Add(hat, Ellipse(90, 48, 56, 10,
            Grad(Mix("#5B2EA6", m.Gray), Mix("#341A6B", m.Gray)), outline));
        Add(hat, Path("M 38,46 Q 90,60 142,46", null,
            Pen(Mix("#C9D4E8", m.Gray), 2.4)));
        // Star charm dangling from the drooping tip.
        Add(hat, Path("M 144,34 L 146,48", null, Pen("#241243", 2)));
        Add(hat, Ellipse(146, 42, 3, 3, Brush(Mix("#17BEBB", m.Gray))));
        Add(hat, Star(146, 56, 7, gold));
        if (m.Sleepy) Rotate(hat, 90, 48, -11);
        else Sway(hat, 90, 48, 1.6, 2.2);
        Add(c, hat);

        // Skeletal feet peeking under the robe.
        foreach (var side in new[] { -1, 1 })
        {
            Add(c, Ellipse(90 + side * 26, 188, 13, 5, bone, outline));
            foreach (var toe in new[] { -7, 0, 7 })
                Add(c, Path($"M {90 + side * 26 + toe},186 L {90 + side * 26 + toe},191",
                    null, Pen("#9A927E", 1.8)));
        }
    }

    /// <summary>Four-point star sparkle shape.</summary>
    private static Path Star(double x, double y, double r, Brush fill) =>
        Path(
            $"M {x},{y - r} Q {x + r * 0.2},{y - r * 0.2} {x + r},{y} " +
            $"Q {x + r * 0.2},{y + r * 0.2} {x},{y + r} " +
            $"Q {x - r * 0.2},{y + r * 0.2} {x - r},{y} " +
            $"Q {x - r * 0.2},{y - r * 0.2} {x},{y - r} Z", fill);

    /// <summary>Crescent moon: gold disc with an offset disc cut out
    /// visually by painting the background color over it.</summary>
    private static Canvas Crescent(double x, double y, double r, Brush fill, string cutHex)
    {
        var canvas = new Canvas();
        Add(canvas, Ellipse(x, y, r, r, fill));
        Add(canvas, Ellipse(x + r * 0.45, y - r * 0.25, r * 0.82, r * 0.82,
            Brush(cutHex)));
        return canvas;
    }

    private static void SkeletalHand(Canvas c, double cx, double cy, int side, Mood m)
    {
        var bone = Brush(Mix("#F2EDE3", m.Gray));
        Add(c, Ellipse(cx, cy, 8, 7, bone, Pen("#14101F", 1.6)));
        for (var i = 0; i < 4; i++)
        {
            var fx = cx + side * (2 + i * 3.4) - 5;
            Add(c, Path($"M {fx},{cy + 5} Q {fx + side * 2},{cy + 13} {fx + side * 4},{cy + 17}",
                null, Pen(Mix("#F2EDE3", m.Gray), 2.6)));
            Add(c, Ellipse(fx + side * 4, cy + 17, 2, 2, bone));
        }
    }

    // ------------------------------------------------------------- Bolt
    // Hover robot: antenna, screen face with pixel expressions, chest
    // light, little arms, hover ring instead of legs.

    private static void DrawBolt(Canvas c, Mood m)
    {
        var shell = Grad(Mix("#9CC8E8", m.Gray), Mix("#3E7CB1", m.Gray));
        var shellDark = Brush(Mix("#2C5A85", m.Gray));
        var outline = Pen("#16324A", 2.4);
        var accent = Brush(Mix("#FFC53D", m.Gray));

        // Hover glow + ring.
        Add(c, Ellipse(90, 184, 40, 10, Brush(m.Working ? "#59FFC53D" : "#333E7CB1")));
        Add(c, Ellipse(90, 176, 34, 9, null, Pen(Mix("#FFC53D", m.Gray), 4)));

        // Arms with claw hands (typing bob while working).
        foreach (var side in new[] { -1, 1 })
        {
            var handY = m.Working ? (m.PawUp ? 128 : 136) : 140;
            Add(c, Path($"M {90 + side * 44},112 Q {90 + side * 66},118 {90 + side * 62},{handY - 8}",
                null, Pen(Mix("#2C5A85", m.Gray), 10)));
            Add(c, Ellipse(90 + side * 62, handY, 10, 10, shell, outline));
            foreach (var claw in new[] { -1, 1 })
                Add(c, Path(
                    $"M {90 + side * 62 + claw * 4},{handY + 8} Q {90 + side * 62 + claw * 9},{handY + 16} {90 + side * 62 + claw * 3},{handY + 19}",
                    null, Pen(Mix("#16324A", m.Gray), 3)));
        }

        // Body: rounded shell, belly panel, chest light, vents, rivets.
        Add(c, Path("M 48,104 Q 48,88 66,86 L 114,86 Q 132,88 132,104 L 128,158 Q 90,170 52,158 Z",
            shell, outline));
        Add(c, Ellipse(90, 134, 30, 24, Brush(Mix("#E8F1F8", m.Gray)), outline));
        var chest = m.Dead ? "#6B7280" : m.Sick ? "#E5383B" : m.Working ? "#FFC53D" : "#37D67A";
        if (m.Working) Add(c, Ellipse(90, 128, 17, 17, Brush("#59FFC53D")));
        Add(c, Ellipse(90, 128, 11, 11, Brush(Mix(chest, m.Gray)), outline));
        Add(c, Ellipse(86, 124, 3.4, 3.4, Brush("#E6FFFFFF")));
        for (var i = 0; i < 3; i++)
            Add(c, Path($"M 72,{146 + i * 6} L 108,{146 + i * 6}",
                null, Pen(Mix("#9CC8E8", m.Gray), 3)));
        foreach (var side in new[] { -1, 1 })
        {
            Add(c, Ellipse(90 + side * 38, 98, 3, 3, accent));
            Add(c, Ellipse(90 + side * 38, 152, 3, 3, accent));
        }

        // Neck + head shell with ear dials.
        Add(c, Rect(80, 76, 20, 12, shellDark));
        foreach (var side in new[] { -1, 1 })
        {
            Add(c, Ellipse(90 + side * 52, 52, 11, 15, shellDark, outline));
            Add(c, Ellipse(90 + side * 52, 52, 5, 8, accent));
        }
        Add(c, Path("M 42,58 Q 42,16 90,14 Q 138,16 138,58 Q 138,84 114,88 L 66,88 Q 42,84 42,58 Z",
            shell, outline));
        Add(c, Path("M 52,30 Q 90,18 128,30", null, Pen("#E8F1F8", 5)));

        // Screen face with pixel expression.
        Add(c, Path("M 56,58 Q 56,30 90,28 Q 124,30 124,58 Q 124,76 106,78 L 74,78 Q 56,76 56,58 Z",
            Grad("#1B2A3A", "#0D1622"), Pen("#16324A", 2)));
        var pixel = m.Dead ? "#6B7280" : m.Sick ? "#FF8A5C" : "#5CF2C8";
        PixelFace(c, m, pixel);

        // Antenna with bobbing tip light.
        var antenna = new Canvas();
        Add(antenna, Path("M 90,16 Q 90,4 96,0", null, Pen(Mix("#2C5A85", m.Gray), 4)));
        if (m.Working) Add(antenna, Ellipse(97, 2, 12, 12, Brush("#59FFC53D")));
        Add(antenna, Ellipse(97, 2, 7, 7,
            Brush(Mix(m.Dead ? "#6B7280" : "#FFC53D", m.Gray)), outline));
        Bob(antenna, 3, 0.9);
        Add(c, antenna);
    }

    private static void PixelFace(Canvas c, Mood m, string color)
    {
        var px = Brush(color);
        void Block(double x, double y, double w = 6, double h = 6) =>
            Add(c, Rect(x, y, w, h, px));
        if (m.Dead)
        {
            foreach (var ex in new[] { 66.0, 102.0 })
            {
                Add(c, Path($"M {ex},44 L {ex + 12},56 M {ex + 12},44 L {ex},56",
                    null, Pen(color, 4)));
            }
            Block(84, 68, 12, 4);
            return;
        }
        if (m.Sleepy || m.EyeScaleY < 0.3)
        {
            Block(66, 50, 14, 4); Block(100, 50, 14, 4);
            Block(86, 66, 8, 4);
            return;
        }
        // Eyes: pixel blocks; hungry/sick get droopy half blocks.
        var eyeH = m.Sick || m.Hungry ? 7 : 13;
        Block(68, 42, 10, eyeH); Block(102, 42, 10, eyeH);
        Block(70, 44, 3.4, 3.4); Block(104, 44, 3.4, 3.4);
        if (m.Working)
        {
            Block(64, 36, 16, 4); Block(100, 36, 16, 4); // focused brows
        }
        // Mouth: smile / flat / wavy by mood, in pixels.
        if (m.Sick || m.Hungry)
        {
            Block(78, 68, 6, 4); Block(84, 65, 12, 4); Block(96, 68, 6, 4);
        }
        else
        {
            Block(76, 63, 6, 4); Block(82, 67, 16, 4); Block(98, 63, 6, 4);
        }
        // Cheek pixels.
        Add(c, Rect(60, 60, 7, 5, Brush("#59FF8FA3")));
        Add(c, Rect(113, 60, 7, 5, Brush("#59FF8FA3")));
    }

    // ------------------------------------------------------------ Ember
    // Fox: orange fur, white chest/tail tip, ear tufts, cheek fluff.

    private static void DrawEmber(Canvas c, Mood m)
    {
        var fur = Grad(Mix("#F59A4C", m.Gray), Mix("#D95F16", m.Gray));
        var cream = Brush(Mix("#FFF3E4", m.Gray));
        var dark = Brush(Mix("#7A3B14", m.Gray));
        var outline = Pen("#3D2110", 2.4);

        // Big fluffy tail with white tip, swaying.
        var tail = new Canvas();
        Add(tail, Path("M 132,172 Q 176,160 174,104 Q 172,72 146,66 Q 128,92 136,124 Q 140,150 120,160 Z",
            fur, outline));
        Add(tail, Path("M 146,66 Q 172,72 174,104 Q 160,96 148,104 Q 136,88 146,66 Z", cream));
        Add(tail, Path("M 150,124 Q 162,118 172,126", null, Pen(Mix("#B44A10", m.Gray), 4)));
        Sway(tail, 90, 172, 5, 1.4);
        Add(c, tail);

        // Tall ears with dark tips and tufts.
        foreach (var side in new[] { -1, 1 })
        {
            var cx = 90 + side * 38;
            Add(c, Poly(new[]
            {
                new Point(cx - side * 22, 68), new Point(cx + side * 4, 8),
                new Point(cx + side * 26, 62),
            }, fur, outline));
            Add(c, Poly(new[]
            {
                new Point(cx - side * 2, 34), new Point(cx + side * 4, 8),
                new Point(cx + side * 14, 38),
            }, dark));
            Add(c, Poly(new[]
            {
                new Point(cx - side * 8, 60), new Point(cx + side * 3, 30),
                new Point(cx + side * 14, 56),
            }, Brush(Mix("#FFD9B3", m.Gray))));
            Add(c, Path($"M {cx + side * 4},10 Q {cx + side * 14},2 {cx + side * 20},6",
                null, Pen(Mix("#7A3B14", m.Gray), 3)));
        }

        // Body + white chest.
        Add(c, Ellipse(90, 120, 58, 62, fur, outline));
        Add(c, Path("M 90,96 Q 116,118 108,152 Q 90,172 72,152 Q 64,118 90,96 Z", cream));
        // Cheek fluff spikes.
        foreach (var side in new[] { -1, 1 })
            Add(c, Poly(new[]
            {
                new Point(90 + side * 52, 92), new Point(90 + side * 76, 104),
                new Point(90 + side * 56, 112), new Point(90 + side * 72, 126),
                new Point(90 + side * 50, 128),
            }, fur, outline));
        // White muzzle.
        Add(c, Ellipse(90, 108, 30, 22, cream));
        Add(c, Ellipse(48, 104, 10, 6, Brush("#59FF8FA3")));
        Add(c, Ellipse(132, 104, 10, 6, Brush("#59FF8FA3")));
        Eyes(c, m, 64, 116, 88, "#2A1608", m.Working, amber: true);
        Add(c, Ellipse(90, 102, 8, 6, Brush(Mix("#2A1608", m.Gray))));
        Add(c, Ellipse(87, 100, 2.6, 2, Brush("#E6FFFFFF")));
        Mouth(c, m, 90, 110, "#2A1608", catMouth: true);
        // Forehead tuft.
        Add(c, Poly(new[]
        {
            new Point(78, 56), new Point(86, 40), new Point(92, 54),
            new Point(100, 40), new Point(104, 58), new Point(90, 64),
        }, fur, outline));

        // Dark-sock legs + paws; typing paw while working.
        foreach (var side in new[] { -1, 1 })
        {
            Add(c, Ellipse(90 + side * 32, 182, 19, 10, dark, outline));
            foreach (var toe in new[] { -8, 0, 8 })
                Add(c, Path($"M {90 + side * 32 + toe},178 L {90 + side * 32 + toe},186",
                    null, Pen("#3D2110", 1.8)));
        }
        if (m.Working)
            Add(c, Ellipse(90, m.PawUp ? 150 : 158, 19, 11, fur, outline));
    }

    // --------------------------------------------------------- face bits

    private static void Eyes(
        Canvas c, Mood m, double leftX, double rightX, double y,
        string color, bool focused, bool amber = false)
    {
        foreach (var ex in new[] { leftX, rightX })
        {
            if (m.Dead)
            {
                Add(c, Path($"M {ex - 7},{y - 7} L {ex + 7},{y + 7} M {ex + 7},{y - 7} L {ex - 7},{y + 7}",
                    null, Pen(color, 3.4)));
                continue;
            }
            var h = 11 * Math.Max(0.12, m.EyeScaleY) * (m.Sleepy ? 0.45 : 1);
            if (amber)
                Add(c, Ellipse(ex, y, 10, h + 2, Brush(Mix("#FFB03A", m.Gray)),
                    Pen(color, 1.6)));
            Add(c, Ellipse(ex, y, amber ? 5.5 : 8, h, Brush(color)));
            if (m.EyeScaleY > 0.3 && !m.Sleepy)
            {
                Add(c, Ellipse(ex + 2.6, y - 3.6, 2.8, 2.8, Brush("#FFFFFF")));
                Add(c, Ellipse(ex - 2.4, y + 3, 1.6, 1.6, Brush("#B3FFFFFF")));
            }
            if (m.Hungry || m.Sick)
                Add(c, Path($"M {ex - 10},{y - 9} Q {ex},{y - 4} {ex + 10},{y - 9}",
                    null, Pen(color, 3)));
            if (focused)
            {
                var dir = ex < 90 ? 1 : -1;
                Add(c, Path($"M {ex - dir * 11},{y - 14} L {ex + dir * 10},{y - 9}",
                    null, Pen(color, 3.4)));
            }
        }
    }

    private static void Mouth(
        Canvas c, Mood m, double cx, double y, string color, bool catMouth)
    {
        if (m.Dead)
        {
            Add(c, Path($"M {cx - 9},{y + 6} L {cx + 9},{y + 6}", null, Pen(color, 3)));
            return;
        }
        if (m.Sleepy)
        {
            Add(c, Ellipse(cx, y + 6, 5, 6, Brush(color)));
            return;
        }
        if (catMouth)
        {
            var lift = m.Sick || m.Hungry ? -4 : 5;
            Add(c, Path(
                $"M {cx},{y} Q {cx - 8},{y + lift + 4} {cx - 15},{y + (m.Hungry ? 6 : 1)} " +
                $"M {cx},{y} Q {cx + 8},{y + lift + 4} {cx + 15},{y + (m.Hungry ? 6 : 1)}",
                null, Pen(color, 3)));
            if (!m.Sick && !m.Hungry)
                Add(c, Poly(new[]
                {
                    new Point(cx - 8, y + 5), new Point(cx - 3, y + 5),
                    new Point(cx - 5.5, y + 11),
                }, Brush("#FFFFFF"), Pen(color, 1.2)));
            return;
        }
        Add(c, Path($"M {cx - 12},{y} Q {cx},{y + (m.Hungry ? -6 : 10)} {cx + 12},{y}",
            null, Pen(color, 3.2)));
    }

    // ------------------------------------------------------------ helpers

    private static void Add(Canvas canvas, UIElement element) =>
        canvas.Children.Add(element);

    private static SolidColorBrush Brush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));

    private static LinearGradientBrush Grad(string top, string bottom) =>
        new((Color)ColorConverter.ConvertFromString(top),
            (Color)ColorConverter.ConvertFromString(bottom),
            new Point(0.35, 0), new Point(0.65, 1));

    private static Pen Pen(string hex, double thickness) =>
        new(Brush(hex), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

    /// <summary>Mixes a hex color toward gray (sick/dead desaturation).</summary>
    private static string Mix(string hex, double gray)
    {
        if (gray <= 0) return hex;
        var col = (Color)ColorConverter.ConvertFromString(hex);
        var lum = (byte)(0.35 * col.R + 0.5 * col.G + 0.15 * col.B);
        byte Channel(byte v) => (byte)(v + (lum - v) * gray);
        return $"#{Channel(col.R):X2}{Channel(col.G):X2}{Channel(col.B):X2}";
    }

    private static Ellipse Ellipse(
        double cx, double cy, double rx, double ry, Brush? fill, Pen? stroke = null)
    {
        var e = new Ellipse
        {
            Width = rx * 2,
            Height = ry * 2,
            Fill = fill,
            Stroke = stroke?.Brush,
            StrokeThickness = stroke?.Thickness ?? 0,
        };
        Canvas.SetLeft(e, cx - rx);
        Canvas.SetTop(e, cy - ry);
        return e;
    }

    private static Rectangle Rect(
        double x, double y, double w, double h, Brush fill)
    {
        var r = new Rectangle { Width = w, Height = h, Fill = fill };
        Canvas.SetLeft(r, x);
        Canvas.SetTop(r, y);
        return r;
    }

    private static Path Path(string data, Brush? fill, Pen? stroke = null) =>
        new()
        {
            Data = Geometry.Parse(data),
            Fill = fill,
            Stroke = stroke?.Brush,
            StrokeThickness = stroke?.Thickness ?? 0,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };

    private static Polygon Poly(Point[] points, Brush fill, Pen? stroke = null) =>
        new()
        {
            Points = new PointCollection(points),
            Fill = fill,
            Stroke = stroke?.Brush,
            StrokeThickness = stroke?.Thickness ?? 0,
            StrokeLineJoin = PenLineJoin.Round,
        };

    private static TextBlock Text(
        string text, double x, double y, double size, string color)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = Brush(color),
        };
        Canvas.SetLeft(t, x);
        Canvas.SetTop(t, y);
        return t;
    }

    private static void Bob(UIElement element, double amplitude, double seconds)
    {
        var transform = new TranslateTransform();
        element.RenderTransform = transform;
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, -amplitude, TimeSpan.FromSeconds(seconds))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
    }

    private static void Sway(
        UIElement element, double cx, double cy, double degrees, double seconds)
    {
        var transform = new RotateTransform(0, cx, cy);
        element.RenderTransform = transform;
        transform.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(-degrees, degrees, TimeSpan.FromSeconds(seconds))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
    }

    private static void Rotate(UIElement element, double cx, double cy, double degrees) =>
        element.RenderTransform = new RotateTransform(degrees, cx, cy);
}
