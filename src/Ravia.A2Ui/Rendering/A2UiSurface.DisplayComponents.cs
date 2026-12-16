namespace Ravia.A2Ui;

public sealed partial class A2UiSurface
{
    private void RenderText(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiTextProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string resolved = EvaluateToString(in props.Text, in evalCtx);
            if (!string.Equals(slotEntry.CachedPrimaryString, resolved, StringComparison.Ordinal))
            {
                slotEntry.CachedPrimaryString = resolved;
                A2UiSlotEntry.WriteUtf8(resolved, ref slotEntry.CachedPrimaryUtf8, ref slotEntry.CachedPrimaryUtf8Length);
                slotEntry.CachedMarkdownSpans = A2UiMarkdownParser.TryParse(resolved);
            }
        }

        Style textStyle = MapTextVariantStyle(props.Variant);
        ApplyWeight(ref textStyle, record.Weight);
        byte headingLevel = MapHeadingLevel(props.Variant);
        bool emitHeading = headingLevel > 0 && !record.Accessibility.Hidden && record.Accessibility.Live == A2UiAccessibilityLive.Off;

        if (slotEntry.CachedMarkdownSpans is { Length: > 0 } spans)
        {
            b.BeginRichText(in textStyle, default, selfId.Value, stableKey);
            for (int i = 0; i < spans.Length; i++)
            {
                ref readonly A2UiMarkdownSpan sp = ref spans[i];
                if (sp.LinkUrl is not null)
                {
                    RichTextSpan linkStyle = RichTextSpan.Inherit with
                    {
                        Color = ColorToken.FromTheme(ThemeColorId.Accent),
                        FontWeight = 600,
                        Flags = RichTextSpanFlags.Underline,
                        LinkId = RichLinkSlotId,
                    };
                    _ = b.AddRichTextSpan(
                        sp.Utf8,
                        in linkStyle,
                        new A2UiDispatchKey(slotKey, record.SlotIndex, i),
                        s_onRichLinkClick);
                }
                else if (sp.IsCode)
                {
                    RichTextSpan codeStyle = RichTextSpan.Inherit with
                    {
                        Color = ColorToken.FromTheme(ThemeColorId.Accent),
                        FontWeight = 600,
                    };
                    _ = b.AddRichTextSpan(sp.Utf8, in codeStyle);
                }
                else if (sp.FontWeight != 0 || sp.Italic)
                {
                    RichTextSpan styled = RichTextSpan.Inherit with
                    {
                        FontWeight = sp.FontWeight,
                        Flags = sp.Italic ? RichTextSpanFlags.Italic : RichTextSpanFlags.None,
                    };
                    _ = b.AddRichTextSpan(sp.Utf8, in styled);
                }
                else
                {
                    _ = b.AddRichTextSpan(sp.Utf8);
                }
            }

            uint richIdx = b.EndRichText();
            if (emitHeading)
            {
                b.SetAccessibilityRole(richIdx, selfId.Value, stableKey, AccessibilityRole.Heading);
            }

            ApplyCommonNodeMetadata(
                ref b,
                richIdx,
                selfId,
                stableKey,
                record,
                slotEntry,
                fallbackLabel: emitHeading ? slotEntry.CachedPrimaryString : null,
                headingLevel: emitHeading ? headingLevel : (byte)0);
            return;
        }

        uint idx = b.Text(in textStyle, slotEntry.PrimaryUtf8Span, selfId.Value, stableKey);
        if (emitHeading)
        {
            b.SetAccessibilityRole(idx, selfId.Value, stableKey, AccessibilityRole.Heading);
        }

        ApplyCommonNodeMetadata(
            ref b,
            idx,
            selfId,
            stableKey,
            record,
            slotEntry,
            fallbackLabel: emitHeading ? slotEntry.CachedPrimaryString : null,
            headingLevel: emitHeading ? headingLevel : (byte)0);
    }

    private void RenderImage(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiImageProps props,
        A2UiSlotEntry slotEntry,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string url = EvaluateToString(in props.Url, in evalCtx);
            if (!string.Equals(slotEntry.CachedUrlString, url, StringComparison.Ordinal))
            {
                slotEntry.CachedUrlString = url;
                slotEntry.CachedImageUrlValid = EffectiveOptions.UrlPolicy.TryResolveImageSource(url, out ImageSource resolvedSrc);
                slotEntry.CachedImageSource = slotEntry.CachedImageUrlValid ? resolvedSrc : ImageSource.None;
            }

            string alt = EvaluateToString(in props.Alt, in evalCtx);
            slotEntry.CachedLabelString = string.IsNullOrEmpty(alt) ? slotEntry.CachedA11yLabel : alt;
        }

        Style imgStyle = MapImageVariantStyle(props.Variant, props.Width, props.Height);
        ApplyWeight(ref imgStyle, record.Weight);

        ImageFit fit = MapImageFit(props.Fit);
        ImageSource source = slotEntry.CachedImageUrlValid ? slotEntry.CachedImageSource : ImageSource.None;

        uint idx = b.Image(
            in imgStyle,
            in source,
            fitOverride: fit,
            placeholderBackground: ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            componentId: selfId.Value,
            stableKey: stableKey,
            altText: slotEntry.CachedLabelString);
        if (!record.Accessibility.Hidden && record.Accessibility.Live == A2UiAccessibilityLive.Off)
        {
            b.SetAccessibilityRole(idx, selfId.Value, stableKey, AccessibilityRole.Image);
        }

        ApplyCommonNodeMetadata(ref b, idx, selfId, stableKey, record, slotEntry, fallbackLabel: slotEntry.CachedLabelString);
    }

    private void RenderIcon(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiIconProps props,
        A2UiSlotEntry slotEntry,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty && string.IsNullOrEmpty(props.CustomSvgPath))
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string resolvedName = EvaluateToString(in props.Name, in evalCtx);
            slotEntry.CachedPrimaryString = resolvedName;
            slotEntry.CachedIcon = A2UiIconMap.Resolve(resolvedName);
        }

        float size = props.Size > 0f ? props.Size : 20f;
        Style iconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(size),
            Height = Dimension.Px(size),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };

        uint idx = !string.IsNullOrEmpty(props.CustomSvgPath)
            ? b.IconPath(in iconStyle, props.CustomSvgPath, componentId: selfId.Value, stableKey: stableKey)
            : b.Icon(in iconStyle, slotEntry.CachedIcon, componentId: selfId.Value, stableKey: stableKey);
        if (!record.Accessibility.Hidden &&
            record.Accessibility.Live == A2UiAccessibilityLive.Off &&
            !string.IsNullOrEmpty(slotEntry.CachedA11yLabel))
        {
            b.SetAccessibilityRole(idx, selfId.Value, stableKey, AccessibilityRole.Image);
        }

        ApplyCommonNodeMetadata(ref b, idx, selfId, stableKey, record, slotEntry);
    }

    private void RenderVideo(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiVideoProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string rawUrl = EvaluateToString(in props.Url, in evalCtx);
            slotEntry.CachedImageUrlValid = EffectiveOptions.UrlPolicy.TryValidateMediaUrl(rawUrl, out string? validated);
            slotEntry.CachedUrlString = validated;

            string title = EvaluateToString(in props.Title, in evalCtx);
            slotEntry.CachedLabelString = string.IsNullOrEmpty(title) ? "Video" : title;
            A2UiSlotEntry.WriteUtf8(slotEntry.CachedLabelString, ref slotEntry.CachedLabelUtf8, ref slotEntry.CachedLabelUtf8Length);
            A2UiSlotEntry.WriteUtf8(
                slotEntry.CachedImageUrlValid ? validated : "Blocked media URL",
                ref slotEntry.CachedPrimaryUtf8,
                ref slotEntry.CachedPrimaryUtf8Length);
        }

        Style containerStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(160f),
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Padding = new Edges(14f, 16f, 14f, 16f),
            Direction = FlexDirection.Column,
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            GapRow = 8f,
        };
        ApplyWeight(ref containerStyle, record.Weight);

        if (slotEntry.CachedImageUrlValid &&
            !string.IsNullOrEmpty(slotEntry.CachedUrlString) &&
            EffectiveOptions.MediaAdapter is { } adapter &&
            adapter.TryRenderVideo(ref b, selfId, stableKey, slotEntry.CachedUrlString, slotEntry.CachedLabelString, in containerStyle))
        {
            return;
        }

        // Built-in zero-GC media card fallback: use semantic OpenButton when interactive so
        // both native HTML <button> and WebGPU/Desktop activate once on Click/Enter/Space.
        uint cardIdx;
        if (slotEntry.CachedImageUrlValid)
        {
            cardIdx = b.OpenButton(
                in containerStyle,
                selfId.Value,
                stableKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                VideoOpenEventSlot);
            ApplyCommonNodeMetadata(ref b, cardIdx, selfId, stableKey, record, slotEntry, fallbackLabel: slotEntry.CachedLabelString);
            b.BindKeyedEvent(selfId, stableKey, VideoOpenEventSlot, UiEventKind.Click, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onVideoOpenClick);
        }
        else
        {
            cardIdx = b.OpenCol(in containerStyle, selfId.Value, stableKey);
            if (!record.Accessibility.Hidden && record.Accessibility.Live == A2UiAccessibilityLive.Off)
            {
                b.SetAccessibilityRole(cardIdx, selfId.Value, stableKey, AccessibilityRole.Group);
            }

            ApplyCommonNodeMetadata(
                ref b,
                cardIdx,
                selfId,
                stableKey,
                record,
                slotEntry,
                extraStates: AccessibilityStates.Disabled,
                fallbackLabel: slotEntry.CachedLabelString);
        }

        Style playIconStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(28f),
            Height = Dimension.Px(28f),
            TextColor = ColorToken.FromTheme(slotEntry.CachedImageUrlValid ? ThemeColorId.Accent : ThemeColorId.Danger),
        };
        _ = b.Icon(in playIconStyle, slotEntry.CachedImageUrlValid ? RaviaIcon.Play : RaviaIcon.Warning);

        Style titleStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in titleStyle, slotEntry.LabelUtf8Span);

        Style subStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in subStyle, slotEntry.PrimaryUtf8Span);
        if (slotEntry.CachedImageUrlValid)
        {
            b.CloseButton();
        }
        else
        {
            b.CloseCol();
        }
    }

    private void RenderAudioPlayer(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiAudioPlayerProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string rawUrl = EvaluateToString(in props.Url, in evalCtx);
            slotEntry.CachedImageUrlValid = EffectiveOptions.UrlPolicy.TryValidateMediaUrl(rawUrl, out string? validated);
            slotEntry.CachedUrlString = validated;

            string desc = EvaluateToString(in props.Description, in evalCtx);
            slotEntry.CachedLabelString = string.IsNullOrEmpty(desc) ? "Audio Track" : desc;
            A2UiSlotEntry.WriteUtf8(slotEntry.CachedLabelString, ref slotEntry.CachedLabelUtf8, ref slotEntry.CachedLabelUtf8Length);
            A2UiSlotEntry.WriteUtf8(
                slotEntry.CachedImageUrlValid ? validated : "Blocked audio URL",
                ref slotEntry.CachedPrimaryUtf8,
                ref slotEntry.CachedPrimaryUtf8Length);
        }

        Style cardStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 12f,
            Padding = new Edges(10f, 14f, 10f, 14f),
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        ApplyWeight(ref cardStyle, record.Weight);

        if (slotEntry.CachedImageUrlValid &&
            !string.IsNullOrEmpty(slotEntry.CachedUrlString) &&
            EffectiveOptions.MediaAdapter is { } adapter &&
            adapter.TryRenderAudio(ref b, selfId, stableKey, slotEntry.CachedUrlString, slotEntry.CachedLabelString, in cardStyle))
        {
            return;
        }

        uint rootIdx = b.OpenRow(in cardStyle, selfId.Value, stableKey);
        if (!record.Accessibility.Hidden && record.Accessibility.Live == A2UiAccessibilityLive.Off)
        {
            b.SetAccessibilityRole(rootIdx, selfId.Value, stableKey, AccessibilityRole.Group);
        }

        ApplyCommonNodeMetadata(ref b, rootIdx, selfId, stableKey, record, slotEntry, fallbackLabel: slotEntry.CachedLabelString);

        uint btnKey = unchecked(stableKey ^ 0x4155_4442u);
        Style btnStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(44f),
            Height = Dimension.Px(44f),
            BorderRadius = Corners.All(22f),
            BorderWidth = 1.5f,
            BorderColor = ColorToken.FromTheme(slotEntry.CachedImageUrlValid ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = ColorToken.FromTheme(slotEntry.CachedImageUrlValid ? ThemeColorId.AccentMuted : ThemeColorId.Surface),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
        };
        uint btnIdx = b.OpenButton(
            in btnStyle,
            selfId.Value,
            btnKey,
            slotEntry.CachedImageUrlValid
                ? (InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple)
                : InteractionFlags.None,
            slotEntry.CachedImageUrlValid ? AudioToggleEventSlot : ElementNode.NoEventSlot);
        b.SetAccessibilityLabel(btnIdx, selfId.Value, btnKey, slotEntry.AudioIsPlaying ? "Pause audio" : "Play audio");
        AccessibilityStates audioBtnStates = !slotEntry.CachedImageUrlValid
            ? AccessibilityStates.Disabled
            : (slotEntry.AudioIsPlaying ? AccessibilityStates.Selected : AccessibilityStates.None);
        if (audioBtnStates != AccessibilityStates.None)
        {
            b.SetAccessibilityState(btnIdx, selfId.Value, btnKey, audioBtnStates);
        }
        if (slotEntry.CachedImageUrlValid)
        {
            b.BindKeyedEvent(selfId, btnKey, AudioToggleEventSlot, UiEventKind.Click, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onAudioToggle);
        }

        Style icoStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Icon(in icoStyle, slotEntry.AudioIsPlaying ? RaviaIcon.Pause : RaviaIcon.Play);
        b.CloseButton();

        Style metaCol = global::Ravia.Style.Default with { Direction = FlexDirection.Column, FlexGrow = 1f, GapRow = 2f };
        _ = b.OpenCol(in metaCol);
        Style titleStyle = global::Ravia.Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in titleStyle, slotEntry.LabelUtf8Span);
        Style subStyle = global::Ravia.Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in subStyle, slotEntry.AudioIsPlaying ? "Playing"u8 : slotEntry.PrimaryUtf8Span);
        b.CloseCol();

        b.CloseRow();
    }

    private void HandleRichLinkClick(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) &&
            entry?.CachedMarkdownSpans is { } spans &&
            (uint)key.SubIndex < (uint)spans.Length)
        {
            string? url = spans[key.SubIndex].LinkUrl;
            InvokeOpenUrl(url);
        }
    }

    private void HandleVideoOpenClick(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null && entry.CachedImageUrlValid)
        {
            InvokeOpenUrl(entry.CachedUrlString);
        }
    }

    private void HandleAudioToggle(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            entry.AudioIsPlaying = !entry.AudioIsPlaying;
            StateHasChanged();
        }
    }

    private void InvokeOpenUrl(string? rawUrl)
    {
        if (EffectiveOptions.UrlPolicy.TryValidateNavigationUri(rawUrl, out Uri? uri) && uri is not null)
        {
            EffectiveOptions.OpenUrlHandler?.Invoke(uri);
        }
    }

    private static byte MapHeadingLevel(string? variant) => variant switch
    {
        "h1" => 1,
        "h2" => 2,
        "h3" => 3,
        "h4" => 4,
        "h5" => 5,
        _ => 0,
    };

    private static Style MapTextVariantStyle(string? variant) => variant switch
    {
        "h1" => global::Ravia.Style.Default with { FontSize = 26f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
        "h2" => global::Ravia.Style.Default with { FontSize = 22f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
        "h3" => global::Ravia.Style.Default with { FontSize = 18f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
        "h4" => global::Ravia.Style.Default with { FontSize = 16f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
        "h5" => global::Ravia.Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
        "caption" => global::Ravia.Style.Default with { FontSize = 12f, FontWeight = 400, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) },
        _ => global::Ravia.Style.Default with { FontSize = 14f, FontWeight = 400, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
    };

    private static Style MapImageVariantStyle(string? variant, float? explicitW, float? explicitH)
    {
        float w = explicitW ?? variant switch
        {
            "icon" => 24f,
            "avatar" => 44f,
            "smallFeature" => 96f,
            "mediumFeature" => 180f,
            "largeFeature" => 280f,
            "header" => 0f,
            _ => 160f,
        };
        float h = explicitH ?? variant switch
        {
            "icon" => 24f,
            "avatar" => 44f,
            "smallFeature" => 96f,
            "mediumFeature" => 130f,
            "largeFeature" => 180f,
            "header" => 160f,
            _ => 120f,
        };

        return global::Ravia.Style.Default with
        {
            Width = w > 0f ? Dimension.Px(w) : Dimension.Percent(100f),
            Height = Dimension.Px(h),
            BorderRadius = variant == "avatar" ? Corners.All(h * 0.5f) : Corners.All(8f),
        };
    }

    private static ImageFit MapImageFit(string? fit) => fit switch
    {
        "contain" => ImageFit.Contain,
        "fill" => ImageFit.Fill,
        "none" => ImageFit.None,
        "scale-down" => ImageFit.Contain,
        _ => ImageFit.Cover,
    };
}
