namespace Ravia.Tests;

/// <summary>Helpers of the <c>M5a1TypographyRichTextSelectionTests</c> cases, used by more than one suite.</summary>
internal static partial class M5a1TypographyRichTextSelectionTestsSupport
{
    internal sealed class MemoizedChildParagraph : RaviaComponent
    {
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            NodeExt ext = new() { IsItalic = true, LetterSpacingPx = 0.5f };
            _ = b.Text(in s, in ext, "Memoized second paragraph."u8, selfId.Value, 501u);
        }
    }

    internal sealed class RichTextAndSelectionScene : RaviaComponent
    {
        private const uint AreaKey = 100u;
        private const uint HeadingKey = 101u;
        private const uint RichKey = 102u;
        private const uint OptOutBtnKey = 103u;
        private const uint OptOutBoxKey = 104u;
        private const uint InputKey = 105u;
        private const ushort MethodLinkSlot = 1;
        private const ushort KeyedLinkSlot = 2;

        private static readonly string[] Tags = ["kyoto", "autumn"];
        private static readonly KeyedEventThunk<string> TagThunk = static (owner, tag, in _) =>
        {
            var self = (RichTextAndSelectionScene)owner;
            self.LastClickedTag = tag;
        };

        public int PhotoCount { get; set; } = 42;
        public int MethodLinkClicks { get; private set; }
        public string LastClickedTag { get; private set; } = string.Empty;
        public MemoizedChildParagraph? ChildInstance { get; private set; }
        public bool IncludeTextInput { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                GapRow = 8f,
                Padding = Edges.All(12f),
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
            };
            _ = b.BeginSelectionArea(in root, selfId.Value, AreaKey);

            Style hStyle = Style.Default with { FontSize = 18f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            NodeExt hExt = new()
            {
                FontFamilyId = RaviaFontRegistry.GetOrRegisterId("TestFont"),
                TextAlign = TextAlign.Start,
                IgnoreTextScale = true,
            };
            _ = b.Text(in hStyle, in hExt, "Heading Title"u8, selfId.Value, HeadingKey);

            Style rStyle = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
            b.BeginRichText(in rStyle, default, selfId.Value, RichKey);
            _ = b.AddRichTextSpan("Count "u8);
            RichTextSpan numSpan = new() { FontWeight = 700, LetterSpacingPx = float.NaN };
            numSpan.SetTabularNums(true);
            _ = b.AddRichTextSpan($"{PhotoCount:D4}", in numSpan);
            _ = b.AddRichTextSpan(" · "u8);
            RichTextSpan methodSpan = new() { Color = ColorToken.FromTheme(ThemeColorId.Accent), LetterSpacingPx = float.NaN, LinkId = MethodLinkSlot };
            methodSpan.SetUnderline(true);
            _ = b.AddRichTextSpan("Help"u8, in methodSpan);
            _ = b.AddRichTextSpan(" "u8);
            for (int i = 0; i < Tags.Length; i++)
            {
                string tag = Tags[i];
                RichTextSpan tagSpan = new() { Color = ColorToken.FromTheme(ThemeColorId.Accent), LetterSpacingPx = float.NaN, LinkId = KeyedLinkSlot };
                tagSpan.SetUnderline(true);
                _ = b.AddRichTextSpan($"#{tag}", in tagSpan, tag, TagThunk);
                _ = b.AddRichTextSpan(" "u8);
            }

            _ = b.EndRichText();

            // Memoized child component inside <SelectionArea>
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out MemoizedChildParagraph? child, out ComponentId childId))
            {
                child = new MemoizedChildParagraph();
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, child);
            }

            ChildInstance = child;
            b.RenderChild(child, childId, paramsChanged: false);

            // Opted-out button via Selectable="false"
            Style btnStyle = Style.Default with { MinHeight = Dimension.Px(32f), Padding = Edges.All(6f) };
            uint btnNode = b.OpenButton(in btnStyle, selfId.Value, OptOutBtnKey, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.PushSelectionOptOut(btnNode, selfId.Value);
            Style small = Style.Default with { FontSize = 12f };
            _ = b.Text(in small, "DoNotCopyButton"u8, selfId.Value, 601u);
            b.CloseButton();

            // Opted-out subtree via <SelectionOptOut>
            _ = b.BeginSelectionOptOut(Style.Default, selfId.Value, OptOutBoxKey);
            _ = b.Text(in small, "DoNotCopyOptOut"u8, selfId.Value, 602u);
            b.EndSelectionOptOut();

            if (IncludeTextInput)
            {
                Style inp = Style.Default with { MinHeight = Dimension.Px(32f), Width = Dimension.Px(200f) };
                _ = b.TextInput(in inp, "InputValue", hasControlledValue: true, componentId: selfId.Value, stableKey: InputKey);
            }

            b.EndSelectionArea();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == MethodLinkSlot && e.Kind == UiEventKind.Click)
            {
                MethodLinkClicks++;
            }
            else if (slotId == KeyedLinkSlot && e.Kind == UiEventKind.Click)
            {
                _ = InvokeKeyedEvent(slotId, in e);
            }
        }
    }
}
