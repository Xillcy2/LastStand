using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Modding;

namespace LastStand;

/// <summary>
/// The question box, drawn over the screen in both interface modes (Meitou and the classic Kenshi look) while someone is asked about: a banner
/// title in the game's region-banner font, how they are dying, the town they would wake up in (step through the safe towns with the arrows),
/// the price and the respawns left, and the two answers. The world behind it is dimmed but stays clickable (the dim layer takes no clicks).
/// Sizes follow the screen height (styles are registered per size step: a style's text scale is fixed).
/// </summary>
sealed class LastStandUi : IUiExtension
{
    public string Id => "LastStand";

    internal static readonly Vector4 Bone = new(0.871f, 0.845f, 0.810f, 1);     // the game's message box text
    internal static readonly Vector4 Muted = new(0.62f, 0.60f, 0.56f, 1);
    internal static readonly Vector4 Blood = new(0.80f, 0.24f, 0.17f, 1);
    internal static readonly Vector4 Amber = new(0.86f, 0.66f, 0.32f, 1);
    /// <summary>The box's look: the game's own window and button skins (true), or flat colours. Set by the screenshot helper to compare.</summary>
    internal static bool Skinned = true;

    public void Register(UiRegistration r) => new Box(r).Install();

    /// <summary>One interface's box (Register may run once per interface: everything lives in this object).</summary>
    sealed class Box(UiRegistration r)
    {
        readonly Dictionary<int, Styles> styles = [];
        string yes = "", no = "", prev = "", next = "";

        sealed record Styles(string Dim, string Panel, string Title, string Rule, string Line, string Small, string Price, string Town, string Button, string Arrow, string Hint);

        public void Install()
        {
            yes = r.RegisterAction("respawn", _ => Answers.Send(true));
            no = r.RegisterAction("die", _ => Answers.Send(false));
            prev = r.RegisterAction("prev", _ => Answers.Step(-1));
            next = r.RegisterAction("next", _ => Answers.Step(+1));
            r.Contribute(UiSlots.Overlay, Build, order: 100);   // both modes (mode: null)
        }

        /// <summary>The styles for a size step (a quarter of the 1080p size), registered the first time that step is drawn.</summary>
        Styles StylesFor(float scale)
        {
            int step = Math.Clamp((int)MathF.Round(scale * 4), 2, 12);
            int key = step * 2 + (Skinned ? 1 : 0);
            if (styles.TryGetValue(key, out var s)) return s;
            float k = step / 4f;
            string n(string name) => $"{name}{step}{(Skinned ? "s" : "f")}";
            var flatButton = new UiStyle
            {
                Background = new Vector4(0.27f, 0.19f, 0.12f, 1), Hover = new Vector4(0.42f, 0.29f, 0.17f, 1), Text = Bone,
                TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = k,
            };
            var skinButton = new UiStyle { Skin = "Kenshi_Button1Skin", Text = Bone, TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = k };
            s = new Styles(
                Dim: r.RegisterStyle(n("dim"), new UiStyle { Background = new Vector4(0, 0, 0, 0.38f) }),
                Panel: r.RegisterStyle(n("panel"), Skinned ? new UiStyle { Skin = "Kenshi_GenericWindowSkin" } : new UiStyle { Background = new Vector4(0.085f, 0.075f, 0.065f, 0.95f) }),
                Title: r.RegisterStyle(n("title"), new UiStyle { Text = Blood, TextAlign = "Center VCenter", FontName = "Kenshi_BannerTextFont", TextScale = k }),
                Rule: r.RegisterStyle(n("rule"), new UiStyle { Background = Blood with { W = 0.75f } }),
                Line: r.RegisterStyle(n("line"), new UiStyle { Text = Bone, TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = k }),
                Small: r.RegisterStyle(n("small"), new UiStyle { Text = Muted, TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_MediumSmall", TextScale = k }),
                Price: r.RegisterStyle(n("price"), new UiStyle { Text = Amber, TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_MediumSmall", TextScale = k }),
                Town: r.RegisterStyle(n("town"), new UiStyle { Text = Bone, TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_Large", TextScale = k }),
                Button: r.RegisterStyle(n("button"), Skinned ? skinButton : flatButton),
                Arrow: r.RegisterStyle(n("arrow"), (Skinned ? skinButton : flatButton) with { FontName = "Kenshi_StandardFont_Large" }),
                Hint: r.RegisterStyle(n("hint"), new UiStyle { Text = Muted with { W = 0.85f }, TextAlign = "Center VCenter", FontName = "Kenshi_StandardFont_MediumSmall", TextScale = k }));
            styles[key] = s;
            return s;
        }

        UiNode Build(UiFrameContext ctx)
        {
            var q = Answers.Showing;
            var root = new UiNode(r.Key("root")) { Visible = q is not null, Pickable = false };
            if (q is null) return root;
            float k = ctx.Viewport.Height / 1080f;
            var s = StylesFor(k);
            float px(float v) => MathF.Round(v * k);

            root.Children.Add(new UiNode(r.Key("dim")) { Style = s.Dim, Pickable = false });

            root.Children.Add(new UiNode(r.Key("title"), UiNodeKind.Label)
            {
                Style = s.Title, Text = Texts.Fallen(q.Name).ToUpperInvariant(),
                Placement = new UiPlacement(UiLength.Fill, px(90), 0, new UiLength(-px(250), 0.42f)),
            });
            root.Children.Add(new UiNode(r.Key("rule")) { Style = s.Rule, Pickable = false,
                Placement = new UiPlacement(px(420), px(3), new UiLength(-px(210), 0.5f), new UiLength(-px(166), 0.42f)) });

            var lines = new List<UiNode>
            {
                Label("cause", s.Line, Texts.Cause(q.Cause), px(28)),
            };
            var chosen = Answers.ChosenPlace;
            if (chosen is not null)
            {
                lines.Add(Label("lead", s.Small, "Wake up in", px(22)));
                var row = new UiNode(r.Key("pick")) { Flow = UiFlow.Row, Gap = px(8), Placement = new UiPlacement(UiLength.Fill, px(44)), Pickable = false };
                bool many = q.Places.Count > 1;
                if (many) row.Children.Add(new UiNode(r.Key("prev"), UiNodeKind.Button) { Style = s.Arrow, Text = "<", Action = prev, Placement = new UiPlacement(px(52), px(44)) });
                row.Children.Add(new UiNode(r.Key("town"), UiNodeKind.Label)
                {
                    Style = s.Town, Text = chosen.Name, Placement = new UiPlacement(new UiLength(many ? -px(2 * 52 + 2 * 8) : 0, 1), px(44)),
                });
                if (many) row.Children.Add(new UiNode(r.Key("next"), UiNodeKind.Button) { Style = s.Arrow, Text = ">", Action = next, Placement = new UiPlacement(px(52), px(44)) });
                lines.Add(row);
                string count = many ? $"   ({Answers.ChosenIndex + 1} of {q.Places.Count})" : "";
                lines.Add(Label("note", s.Small, chosen.Note + count, px(22)));
            }
            else lines.Add(Label("none", s.Small, "No safe town anywhere: they would be patched up where they lie.", px(44)));
            if (Texts.Price(q.Fee, q.Belongings) is { } price) lines.Add(Label("price", s.Price, price, px(22)));
            if (Texts.RespawnsLeft(q.RespawnsLeft) is { } left) lines.Add(Label("left", q.RespawnsLeft == 1 ? s.Price : s.Small, left, px(22)));

            var buttons = new UiNode(r.Key("answers")) { Flow = UiFlow.Row, Gap = px(14), Placement = new UiPlacement(UiLength.Fill, px(46)), Pickable = false };
            string wake = chosen is null ? "Patch them up" : Fit($"Wake up in {chosen.Name}", 26, "Wake up");
            buttons.Children.Add(new UiNode(r.Key("yes"), UiNodeKind.Button) { Style = s.Button, Text = wake, Action = yes, Placement = new UiPlacement(px(283), px(46)) });
            buttons.Children.Add(new UiNode(r.Key("no"), UiNodeKind.Button) { Style = s.Button, Text = "Let them die", Action = no, Placement = new UiPlacement(px(283), px(46)) });

            float pad = px(20), gap = px(10);
            float height = pad * 2 + lines.Sum(l => l.Placement.Height.Resolve(0)) + gap * lines.Count + px(12) + px(46);
            var panel = new UiNode(r.Key("panel"))
            {
                Style = s.Panel, Flow = UiFlow.Column, Padding = pad, Gap = gap,
                Placement = new UiPlacement(px(620), height, new UiLength(-px(310), 0.5f), new UiLength(-px(150), 0.42f)),
            };
            panel.Children.AddRange(lines);
            panel.Children.Add(new UiNode(r.Key("space")) { Placement = new UiPlacement(UiLength.Fill, px(2)), Pickable = false });
            panel.Children.Add(buttons);
            root.Children.Add(panel);

            string keys = q.Places.Count > 1 ? "Enter: wake up        Left / Right: another town" : "Enter: wake up";
            root.Children.Add(new UiNode(r.Key("keys"), UiNodeKind.Label)
            {
                Style = s.Hint, Text = keys + (Answers.Paused ? "        The game is paused." : ""),
                Placement = new UiPlacement(UiLength.Fill, px(24), 0, new UiLength(-px(150) + height + px(8), 0.42f)),
            });
            return root;

            UiNode Label(string id, string style, string text, float h) =>
                new(r.Key(id), UiNodeKind.Label) { Style = style, Text = text, Placement = new UiPlacement(UiLength.Fill, h) };
        }

        /// <summary>The text, or the short form when it is longer than <paramref name="max"/> characters (no word wrap on buttons).</summary>
        static string Fit(string text, int max, string shorter) => text.Length <= max ? text : shorter;
    }
}

/// <summary>
/// The window thread's side of the question: which place is chosen in the box, and sending the answer (resuming the game first when Last Stand
/// paused it: a mod's commands wait while the game is paused). Shared by the box's buttons and the keys.
/// </summary>
static class Answers
{
    static long chosenFor;
    static int chosen;
    static long sentFor;

    /// <summary>The question to draw: the open one, unless its answer was just sent (it closes on the next tick).</summary>
    internal static Question? Showing => LastStandSystem.Current?.Question is { } q && q.Serial != sentFor ? q : null;

    internal static bool Paused => Host.PausedByUs;

    internal static int ChosenIndex
    {
        get
        {
            if (Showing is not { } q) return -1;
            if (chosenFor != q.Serial) { chosenFor = q.Serial; chosen = q.Chosen; }
            return q.Places.Count == 0 ? -1 : Math.Clamp(chosen, 0, q.Places.Count - 1);
        }
    }

    internal static Destination? ChosenPlace => Showing is { } q && ChosenIndex is var i and >= 0 ? q.Places[i] : null;

    internal static void Step(int by)
    {
        if (Showing is not { Places.Count: > 1 } q) return;
        int i = ChosenIndex;
        chosen = ((i + by) % q.Places.Count + q.Places.Count) % q.Places.Count;
    }

    internal static void Send(bool respawn)
    {
        if (Showing is not { } q || LastStandMod.Context is not { } c) return;
        string? place = respawn ? ChosenPlace?.Key : null;   // read before the box closes
        sentFor = q.Serial;
        Host.Answered(Host.LastHost);
        c.Enqueue(new LastStandAnswer(q.Serial, respawn, place) { Tick = c.Tick + 1 });
    }
}
