---
title: "TextInput & macOS IME"
description: "Zero-GC UTF-8 single-line text input with caret, selection, clipboard, password masking, and native macOS NSTextInputClient IME support."
---

`<TextInput>` is a zero-GC single-line text editor backed by [`TextInputBuffer`](/api/ravia/textinputbuffer/) (a reusable unmanaged-style UTF-8 byte buffer) with full desktop editing, clipboard integration (`Cmd+C/V/X/A`), password masking, and native macOS `NSTextInputClient` IME composition.

## Example

[!code-razor[TextInputExample.razor](../../../../../snippets/Ravia.Learn.Snippets/TextInputExample.razor)]

[!code-csharp[TextInputExample.razor.cs](../../../../../snippets/Ravia.Learn.Snippets/TextInputExample.razor.cs)]

## Attributes & Events

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Value` | `string` (optional) | *(uncontrolled)* | Controlled text value. Omit `Value` to let `TextInputStateTable` own the buffer (read via `TryGetInputUtf8` / `GetInputText`). |
| `Placeholder` | `string` | `""` | Muted placeholder text rendered when the buffer is empty. |
| `IsPassword` | `bool` | `false` | Masks each Unicode scalar with `•` and automatically suppresses OS IME composition and clipboard copy/cut. |
| `ReadOnly` | `bool` | `false` | Allows focus, caret navigation, selection, and copy (`Cmd+C`), while blocking edits and OS IME popups. |
| `Autofill` | `AutofillContentType` | `None` | OS autofill, SMS OTP, and soft-keyboard hint (`None`, `OneTimeCode`, `Email`, `Password`, `NewPassword`, `Username`, `Phone`, `Name`, `PostalCode`, `StreetAddress`, `Url`). Accepts shorthand (`Autofill="OneTimeCode"`), qualified (`AutofillContentType.Email`), or dynamic `@expr`. |
| `@key` | `uint` / `int` / `string` | auto | Stable identity key preserving buffer, caret, selection, and horizontal scroll state. |
| `Class` | `string` | — | Tailwind utilities (e.g., `h-10 px-3 bg-surface border border-subtle focus:ring-2 rounded-lg text-primary`). |
| `OnInput` | Method name (`Handler(e)`) | — | Fires whenever committed text changes. **During IME composition, fires only on commit/unmark**—never on intermediate Pinyin/Kana preedit syllables. |
| `OnChange` | Method name (`Handler(e)`) | — | Fires on blur or `Enter` if the buffer was edited since focus. |
| `OnSubmit` | Method name (`Handler` / `Handler(e)`) | — | Fires when pressing `Enter` (outside active IME candidate selection). |

## Built-In Desktop Editing & Selection

- **Mouse selection:** Click to position caret (via native Rust glyph hit-testing), drag to select, **double-click** to select word, **triple-click** to select entire text.
- **Keyboard navigation:** `Left`/`Right`, `Option+Left/Right` (word jump), `Home`/`End`/`Cmd+Left/Right`, `Shift+...` selection extension, `Backspace`/`Delete` (grapheme/word-safe UTF-8).
- **Clipboard:** `Cmd+C`, `Cmd+X`, `Cmd+V`, `Cmd+A` wired to macOS `NSPasteboard` (and `InMemoryClipboard` in headless tests).

## Native macOS IME (`NSTextInputClient`)

When a non-password, non-read-only `<TextInput>` has keyboard focus on macOS, `MacOsWindowBackend` routes key events through AppKit's `NSTextInputClient` (`interpretKeyEvents:`):

- **Dead keys (`Option+E` + `e` → `é`):** Renders underlined preedit in-place and commits on the second keystroke.
- **Press-and-hold accents:** Honors macOS's explicit UTF-16 `replacementRange` so holding `e` and picking `ê` replaces the base character cleanly (`éê`, never `éeê`).
- **CJK candidate popups (Pinyin, Japanese, Korean):** Computes exact screen-space caret bounds via `firstRectForCharacterRange:` so macOS anchors the candidate window directly under the marked clause, while rendering a subtle underline under the full preedit and a thicker accent underline under the active selected clause.
- **Clean lifecycle transitions:** `Escape` cancels uncommitted preedit without firing `OnInput`; clicking away, window blur (`resignKey`), or `Cmd+A/V/X` commits active preedit cleanly; programmatic `Value` overwrites or slot unmounting automatically call AppKit `discardMarkedText`.

## Mobile OS Autofill & SMS OTP (`AutofillContentType`)

When running under the bare mobile hosts (`Ravia.Host.iOS` and `Ravia.Host.Android`), the pooled native `<TextInput>` overlay translates `Autofill` into native OS keyboard and autofill traits with `0 B` steady-state GC:

- **iOS (`UITextField`):** Sets `TextContentType` (`oneTimeCode`, `emailAddress`, `password`, `newPassword`, `username`, `telephoneNumber`, `name`, `postalCode`, `fullStreetAddress`, `URL`), `KeyboardType` (`EmailAddress`, `PhonePad`, `Url`, or `Default`), `AutocorrectionType`, and `AutocapitalizationType`, resetting all traits cleanly on `None` and calling `ReloadInputViews()` whenever traits change while the pooled field is already first responder.
- **Android (`EditText`, API 26+):** Calls `AutofillManager.Cancel()` when focus moves between pooled `<TextInput>` targets, updates `SetAutofillHints` (`smsOTPCode`, `emailAddress`, `password`, `newPassword`, `username`, `phoneNumber`, `personName`, `postalCode`, `postalAddress`) + `ImportantForAutofill`, and maps `Password`/`NewPassword` with `IsPassword="false"` (revealed password toggles) to `InputTypes.TextVariationVisiblePassword`.

## Multi-Line `<TextArea>`

Use `<TextArea @bind-Value="_notes" Rows="4" Placeholder="Write notes..." OnSubmit="Save" />` for multi-line wrapped UTF-8 editing:

- **`Enter` inserts `\n`**; **`Cmd/Ctrl+Enter`** flushes `OnChange` and dispatches `OnSubmit`.
- **Sticky caret column** across `Up`/`Down`/`PageUp`/`PageDown`, logical-line `Home`/`End`, and document `Cmd/Ctrl+Up/Down`.
- **Vertical scrolling with scroll chaining:** wheel/trackpad scrolling pans the `<TextArea>` internally and seamlessly chains outward to enclosing `<ScrollView>` containers at top/bottom boundaries.
- **Zero-GC selection & IME:** per-visual-line selection highlights and wrapped IME preedit underlines are measured via native `cosmic-text` FFI into `stackalloc` buffers with `0 B` steady-state GC.

## Next Steps

- [Tutorial: Bounded image gallery & IME search](/tutorials/image-gallery/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
