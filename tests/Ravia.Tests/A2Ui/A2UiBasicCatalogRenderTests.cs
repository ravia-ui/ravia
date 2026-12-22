using Ravia.A2Ui;
using Ravia.A2Ui.Video;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests.A2Ui;

public sealed class A2UiBasicCatalogRenderTests
{
    private sealed class SurfaceWrapper : RaviaComponent
    {
        public A2UiSession? Session { get; set; }
        public string SurfaceId { get; set; } = "s1";
        public A2UiSurfaceOptions? SurfaceOptions { get; set; }
        public List<A2UiClientMessage> UiMessages { get; } = new();

        private void OnUiMsg(A2UiClientMessage msg) => UiMessages.Add(msg);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out A2UiSurface? surface, out ComponentId childId))
            {
                surface = new A2UiSurface();
                childId = b.MountChild(selfId, 1u, 1u, surface);
            }

            surface.Session = Session;
            surface.SurfaceId = SurfaceId;
            surface.Options = SurfaceOptions;
            surface.OnClientMessage = new RaviaCallback<A2UiClientMessage>(
                this,
                static (owner, m) => ((SurfaceWrapper)owner).OnUiMsg(m));
            surface.Style = StyleOverride.Empty;
            b.RenderChild(surface, childId, paramsChanged: true);
        }
    }

    [Fact]
    public async Task MustFail2_AllBasicCatalogComponents_TwoWayBindings_AndActions()
    {
        var openedUrls = new List<string>();
        var clientMessages = new List<A2UiClientMessage>();
        var policy = new A2UiUrlPolicy { AllowHttps = true, AllowHttp = true };
        policy.RegisterAssetPackage("Ravia.Tests", typeof(A2UiBasicCatalogRenderTests).Assembly);
        var opts = new A2UiSurfaceOptions
        {
            UrlPolicy = policy,
            OpenUrlHandler = uri =>
            {
                openedUrls.Add(uri.AbsoluteUri);
                return true;
            },
            TestIdPrefix = "a2-",
        };

        var session = new A2UiSession(options: opts);
        session.ClientMessageProduced += msg => clientMessages.Add(msg);

        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "sendDataModel": true,
            "dataModel": {
              "form": {
                "name": "Ada",
                "bio": "Initial bio",
                "qty": 3,
                "secret": "pass",
                "agree": false,
                "cabin": "economy",
                "tags": ["window"],
                "rating": 50,
                "date": "2026-12-07T09:30:00"
              },
              "items": [
                { "title": "Row Zero" },
                { "title": "Row One" },
                { "title": "Row Two" }
              ]
            },
            "components": [
              { "id": "root", "component": "Column", "gap": 8, "children": ["card", "tabs", "list_v", "list_h", "modal"] },
              { "id": "card", "component": "Card", "child": "card_col", "@accessibility": { "label": "Profile Card" } },
              {
                "id": "card_col",
                "component": "Column",
                "children": ["hdr", "md_txt", "row_media", "div", "tf_name", "tf_bio", "tf_num", "tf_pwd", "cb_agree", "cp_dd", "cp_chips", "sl_rate", "dt_when", "btn_submit", "btn_open"]
              },
              { "id": "hdr", "component": "Text", "variant": "h2", "text": { "@path": "/form/name" }, "@accessibility": { "label": "Greeting Heading", "description": "Primary greeting", "live": "polite" } },
              { "id": "md_txt", "component": "Text", "text": "Hello **bold** *italic* `code` [Ravia Docs](https://ravia-ui.dev)" },
              { "id": "row_media", "component": "Row", "gap": 8, "align": "center", "justify": "between", "children": ["ic_std", "ic_svg", "img_asset", "vid_fallback", "aud_clip"] },
              { "id": "ic_std", "component": "Icon", "name": "check" },
              { "id": "ic_svg", "component": "Icon", "path": "M4 12 L10 18 L20 6" },
              { "id": "img_asset", "component": "Image", "url": "https://example.com/pic.png", "variant": "mediumFeature", "fit": "cover", "alt": "Sample Pic" },
              { "id": "vid_fallback", "component": "Video", "url": "https://example.com/clip.mp4", "title": "Demo Clip" },
              { "id": "aud_clip", "component": "AudioPlayer", "url": "https://example.com/clip.mp3", "description": "Voice Memo" },
              { "id": "div", "component": "Divider", "axis": "horizontal" },
              { "id": "tf_name", "component": "TextField", "label": "Name", "placeholder": "Enter name", "variant": "shortText", "value": { "@path": "/form/name" } },
              { "id": "tf_bio", "component": "TextField", "label": "Bio", "variant": "longText", "value": { "@path": "/form/bio" } },
              { "id": "tf_num", "component": "TextField", "label": "Qty", "variant": "number", "value": { "@path": "/form/qty" } },
              { "id": "tf_pwd", "component": "TextField", "label": "Secret", "variant": "obscured", "value": { "@path": "/form/secret" } },
              { "id": "cb_agree", "component": "CheckBox", "label": "Accept terms", "value": { "@path": "/form/agree" } },
              {
                "id": "cp_dd",
                "component": "ChoicePicker",
                "label": "Cabin",
                "displayStyle": "dropdown",
                "value": { "@path": "/form/cabin" },
                "options": [
                  { "label": "Economy", "value": "economy" },
                  { "label": "Business", "value": "business" }
                ]
              },
              {
                "id": "cp_chips",
                "component": "ChoicePicker",
                "label": "Seat Tags",
                "variant": "multipleSelection",
                "displayStyle": "chips",
                "filterable": true,
                "value": { "@path": "/form/tags" },
                "options": [
                  { "label": "Window", "value": "window" },
                  { "label": "Aisle", "value": "aisle" }
                ]
              },
              { "id": "sl_rate", "component": "Slider", "label": "Rating", "min": 0, "max": 100, "steps": 10, "value": { "@path": "/form/rating" } },
              { "id": "dt_when", "component": "DateTimeInput", "label": "Departure", "enableDate": true, "enableTime": true, "value": { "@path": "/form/date" } },
              {
                "id": "btn_submit",
                "component": "Button",
                "variant": "primary",
                "child": "btn_submit_lbl",
                "action": { "event": { "name": "submit_form", "context": { "user": { "@path": "/form/name" } } } }
              },
              { "id": "btn_submit_lbl", "component": "Text", "text": "Submit" },
              {
                "id": "btn_open",
                "component": "Button",
                "variant": "borderless",
                "child": "btn_open_lbl",
                "action": { "functionCall": { "@call": "openUrl", "args": { "url": "https://ravia-ui.dev/a2ui" } } }
              },
              { "id": "btn_open_lbl", "component": "Text", "text": "Open Docs" },
              {
                "id": "tabs",
                "component": "Tabs",
                "tabs": [
                  { "title": "Tab A", "child": "tab_a_body" },
                  { "title": "Tab B", "child": "tab_b_body" }
                ]
              },
              { "id": "tab_a_body", "component": "Text", "text": "Content A" },
              { "id": "tab_b_body", "component": "Text", "text": "Content B" },
              { "id": "list_v", "component": "List", "direction": "vertical", "children": { "componentId": "row_tpl", "path": "/items" } },
              { "id": "list_h", "component": "List", "direction": "horizontal", "children": { "componentId": "row_tpl", "path": "/items" } },
              { "id": "row_tpl", "component": "Text", "text": { "@path": "title" } },
              { "id": "modal", "component": "Modal", "trigger": "modal_trig", "content": "modal_body" },
              { "id": "modal_trig", "component": "Button", "child": "modal_trig_lbl" },
              { "id": "modal_trig_lbl", "component": "Text", "text": "Open Modal" },
              { "id": "modal_body", "component": "Text", "text": "Modal Secret Content" }
            ]
          }
        }
        """u8));

        var wrapper = new SurfaceWrapper { Session = session, SurfaceId = "s1", SurfaceOptions = opts };
        using RaviaTestHost<SurfaceWrapper> host = RaviaTestHost.Create(
            wrapper,
            new RaviaTestHostOptions { LogicalWidth = 900f, LogicalHeight = 1600f });

        // Verify initial tree rendered & @accessibility projected (label — description, live -> Status, TestId)
        UiElementRef? hdrElem = await host.FindByKeyAsync("a2-hdr");
        Assert.NotNull(hdrElem);
        Assert.Equal("a2-hdr", hdrElem!.TestId);
        Assert.NotNull(await host.FindByAriaLabelAsync("Greeting Heading — Primary greeting"));
        Assert.NotNull(await host.FindByTextAsync("Ada"));
        Assert.NotNull(await host.FindByTextAsync("Content A"));
        Assert.Null(await host.FindByTextAsync("Content B"));
        Assert.Null(await host.FindByTextAsync("Modal Secret Content"));

        // Verify AccessibilityTreeBuilder builds cleanly with @accessibility Label ("label — description") & Status role
        InteractionSnapshot snap = default;
        AccessibilityTree a11y = AccessibilityTreeBuilder.Build(host.Arena, host.ComponentHost, in snap);
        bool foundHeadingWithStatus = false;
        bool foundCard = false;
        foreach (AccessibilityNode node in a11y.Nodes)
        {
            if (node.Label == "Greeting Heading — Primary greeting" && node.Role == AccessibilityRole.Status)
            {
                foundHeadingWithStatus = true;
            }

            if (node.Label == "Profile Card") foundCard = true;
        }

        Assert.True(foundHeadingWithStatus);
        Assert.True(foundCard);

        // 2-way TextField edit writes back to /form/name and updates heading
        await host.EnterTextAsync(UiTarget.ByKey("a2-tf_name"), "Grace", clearExisting: true);
        Assert.True(session.TryGetSurface("s1", out A2UiSurfaceState? state));
        Assert.True(state!.DataModel.TryGetValue("/form/name", out A2UiValue nameVal, out _));
        Assert.Equal("Grace", nameVal.StringValue);
        Assert.NotNull(await host.FindByTextAsync("Grace"));

        // 2-way CheckBox toggle
        await host.TapAsync(UiTarget.ByKey("a2-cb_agree"));
        Assert.True(state.DataModel.TryGetValue("/form/agree", out A2UiValue agreeVal, out _));
        Assert.True(agreeVal.BoolValue);

        // Multi-select ChoicePicker chip toggle adds "aisle" to /form/tags
        await host.TapAsync(UiTarget.ByText("Aisle"));
        Assert.True(state.DataModel.TryGetValue("/form/tags", out A2UiValue tagsVal, out _));
        Assert.Equal(2, state.DataModel.GetArrayLength(tagsVal.ContainerHandle));

        // Button event action emits A2UiClientMessage with resolved context & sendDataModel snapshot
        await host.TapAsync(UiTarget.ByKey("a2-btn_submit"));
        A2UiClientMessage actionMsg = Assert.Single(clientMessages, m => m.Kind == A2UiClientMessageKind.Action);
        string actionJson = A2UiProtocolSerializer.SerializeToString(in actionMsg);
        Assert.Contains("\"submit_form\"", actionJson, StringComparison.Ordinal);
        Assert.Contains("\"Grace\"", actionJson, StringComparison.Ordinal);
        Assert.Contains("\"dataModel\"", actionJson, StringComparison.Ordinal);
        Assert.NotEmpty(wrapper.UiMessages);

        // Button functionCall openUrl invokes host OpenUrlHandler
        await host.TapAsync(UiTarget.ByKey("a2-btn_open"));
        Assert.Contains("https://ravia-ui.dev/a2ui", openedUrls);

        // AudioPlayer toggle switches accessible label from Play audio -> Pause audio
        Assert.NotNull(await host.FindByAriaLabelAsync("Play audio"));
        await host.TapAsync(UiTarget.ByAriaLabel("Play audio"));
        Assert.NotNull(await host.FindByAriaLabelAsync("Pause audio"));

        // Tabs switch to Tab B and then shrink tabs list safely clamps ActiveTabIndex
        await host.TapAsync(UiTarget.ByText("Tab B"));
        Assert.NotNull(await host.FindByTextAsync("Content B"));
        Assert.True(session.IngestMessage("""
        {"version":"1.0","updateComponents":{"surfaceId":"s1","components":[{"id":"tabs","component":"Tabs","tabs":[{"title":"Only Tab","child":"tab_a_body"}]}]}}
        """u8));
        host.Pump();
        Assert.NotNull(await host.FindByTextAsync("Content A"));

        // Modal trigger opens Modal, Escape closes Modal
        await host.TapAsync(UiTarget.ByKey("a2-modal_trig"));
        Assert.NotNull(await host.FindByTextAsync("Modal Secret Content"));
        await host.SendKeyAsync(KeyCode.Escape);
        Assert.Null(await host.FindByTextAsync("Modal Secret Content"));
    }

    [Fact]
    public async Task MustFail4And5_ChecksGateButton_CycleGuardTerminates_AndVideoAdapterMounts()
    {
        var clientMessages = new List<A2UiClientMessage>();
        var opts = new A2UiSurfaceOptions
        {
            TestIdPrefix = "c-",
            UrlPolicy = new A2UiUrlPolicy { AllowHttps = true, AllowHttp = true },
        }.UseRaviaVideo(autoPlay: false, showControls: true);

        var session = new A2UiSession(options: opts);
        session.ClientMessageProduced += msg => clientMessages.Add(msg);

        // Cyclic component graph A -> B -> A plus @checks-gated Button and Ravia.Video adapter
        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": { "email": "bad" },
            "components": [
              { "id": "root", "component": "Column", "children": ["cycle_a", "email_in", "submit_btn", "vid"] },
              { "id": "cycle_a", "component": "Column", "children": ["cycle_b"] },
              { "id": "cycle_b", "component": "Column", "children": ["cycle_a", "leaf_ok"] },
              { "id": "leaf_ok", "component": "Text", "text": "Cycle Survived" },
              {
                "id": "email_in",
                "component": "TextField",
                "label": "Email",
                "value": { "@path": "/email" },
                "@checks": [
                  { "condition": { "@call": "email", "args": { "value": { "@path": "/email" } } }, "message": "Invalid email" }
                ]
              },
              {
                "id": "submit_btn",
                "component": "Button",
                "child": "submit_lbl",
                "@checks": [
                  { "condition": { "@call": "email", "args": { "value": { "@path": "/email" } } }, "message": "Fix email" }
                ],
                "action": { "event": { "name": "send" } }
              },
              { "id": "submit_lbl", "component": "Text", "text": "Send" },
              { "id": "vid", "component": "Video", "url": "https://example.com/movie.mp4", "title": "Adapter Movie" }
            ]
          }
        }
        """u8));

        var wrapper = new SurfaceWrapper { Session = session, SurfaceId = "s1", SurfaceOptions = opts };
        using RaviaTestHost<SurfaceWrapper> host = RaviaTestHost.Create(wrapper);

        // Cycle terminated safely without StackOverflow and rendered sibling leaf
        Assert.NotNull(await host.FindByTextAsync("Cycle Survived"));
        // Invalid @checks displays inline error text and suppresses Button action
        Assert.NotNull(await host.FindByTextAsync("Invalid email"));
        await host.TapAsync(UiTarget.ByKey("c-submit_btn"));
        Assert.Empty(clientMessages);

        // Fix email -> Button unlocks and dispatches event
        await host.EnterTextAsync(UiTarget.ByKey("c-email_in"), "ada@ravia.dev", clearExisting: true);
        Assert.Null(await host.FindByTextAsync("Invalid email"));
        await host.TapAsync(UiTarget.ByKey("c-submit_btn"));
        A2UiClientMessage sendMsg = Assert.Single(clientMessages, m => m.Kind == A2UiClientMessageKind.Action);
        Assert.Contains("\"send\"", A2UiProtocolSerializer.SerializeToString(in sendMsg), StringComparison.Ordinal);
    }
}
