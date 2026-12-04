using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Platform;
using static OpenClicky.Windows.Platform.NativeMethods;

namespace OpenClicky.Windows.Platform;

/// <summary>
/// FocusedFieldReader, SelectedTextReader, WriteInPlace's target capture and AccessibleElementLocator's
/// tree walk, over UI Automation. Read-only and bounded; "unknown" whenever UIA does not answer in time.
/// </summary>
public sealed class FocusedElementReader : IFocusedElementReader
{
    private const int MaximumValueCharacters = 20_000;
    private static readonly TimeSpan SnapshotTimeout = TimeSpan.FromSeconds(0.6);
    private static readonly TimeSpan TargetTimeout = TimeSpan.FromSeconds(0.3);
    private static readonly TimeSpan TreeWalkBudget = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan TreeWalkTimeout = TimeSpan.FromSeconds(1);
    /// <summary>The password search runs before every capture that may leave the PC: kept short.</summary>
    private static readonly TimeSpan PasswordSearchTimeout = TimeSpan.FromSeconds(0.4);
    private const int MaximumPasswordFields = 20;

    private static readonly HashSet<string> ActionableRoles = new(StringComparer.Ordinal)
    {
        "Button", "Hyperlink", "MenuItem", "SplitButton", "CheckBox", "RadioButton", "ComboBox", "Edit", "TabItem", "TreeItem", "ListItem",
    };

    public Task<FocusedFieldSnapshot> SnapshotAsync(CancellationToken cancellationToken = default) =>
        UiaSupport.RunAsync(ReadSnapshot, SnapshotTimeout, ForegroundAppOnlySnapshot(), cancellationToken);

    public Task<FocusedTextTarget?> FocusedTextTargetAsync(CancellationToken cancellationToken = default) =>
        UiaSupport.RunAsync<FocusedTextTarget?>(ReadFocusedTextTarget, TargetTimeout, null, cancellationToken);

    public Task<bool> StillHasFocusAsync(FocusedTextTarget target, CancellationToken cancellationToken = default) =>
        UiaSupport.RunAsync(() =>
        {
            var current = ReadFocusedTextTarget();
            return current is not null && current.IsSameElement(target);
        }, TargetTimeout, false, cancellationToken);

    public Task<string?> TextBeforeCaretAsync(FocusedTextTarget target, int maximumCharacters, CancellationToken cancellationToken = default) =>
        UiaSupport.RunAsync<string?>(() => ReadTextBeforeCaret(target, maximumCharacters), TargetTimeout, null, cancellationToken);

    public Task<IReadOnlyList<string>> NearbyTermsAsync(int limit = 40, CancellationToken cancellationToken = default) =>
        UiaSupport.RunAsync<IReadOnlyList<string>>(() => ReadNearbyTerms(limit), TreeWalkTimeout, [], cancellationToken);

    public Task<string?> SelectedTextAsync(CancellationToken cancellationToken = default) =>
        UiaSupport.RunAsync(ReadSelectedText, SnapshotTimeout, null, cancellationToken);

    public async Task<string?> FocusedBoxTextAsync(int maximumCharacters = 6_000, CancellationToken cancellationToken = default)
    {
        var snapshot = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
        if (!snapshot.IsEditable || snapshot.IsSecure || snapshot.Value is not { } value) return null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumCharacters) return null;
        return value;
    }

    public Task<IReadOnlyList<AccessibleControl>> CaptionedControlsInForegroundWindowAsync(CancellationToken cancellationToken = default) =>
        UiaSupport.RunAsync<IReadOnlyList<AccessibleControl>>(ReadCaptionedControls, TreeWalkTimeout, [], cancellationToken);

    /// <summary>The focused field and a search of the foreground window run side by side, each with its own timeout, so
    /// a slow tree (a big web page) never loses the focused password field.</summary>
    public async Task<IReadOnlyList<PixelRect>> PasswordFieldsInForegroundWindowAsync(CancellationToken cancellationToken = default)
    {
        var focused = UiaSupport.RunAsync<IReadOnlyList<PixelRect>>(ReadFocusedPasswordField, TargetTimeout, [], cancellationToken);
        var inWindow = UiaSupport.RunAsync<IReadOnlyList<PixelRect>>(ReadPasswordFieldsInForegroundWindow, PasswordSearchTimeout, [], cancellationToken);
        var fields = (await focused.ConfigureAwait(false)).Concat(await inWindow.ConfigureAwait(false));
        return fields.Where(field => !field.IsEmpty).Distinct().ToList();
    }

    // ------------------------------------------------------------------ snapshot

    private static FocusedFieldSnapshot ForegroundAppOnlySnapshot()
    {
        var foreground = GetForegroundWindow();
        if (foreground == 0) return FocusedFieldSnapshot.Unknown;
        var description = ProcessDescriber.Describe(ProcessIdOf(foreground));
        return new FocusedFieldSnapshot { AppProcessName = description.ImageName, AppName = description.DisplayName, ProcessId = description.ProcessId };
    }

    private static FocusedFieldSnapshot ReadSnapshot()
    {
        var snapshot = ForegroundAppOnlySnapshot();
        var focused = UiaSupport.Safe(() => AutomationElement.FocusedElement);
        if (focused is null) return snapshot;

        var processId = UiaSupport.Safe(() => focused.Current.ProcessId);
        if (processId != 0 && processId != snapshot.ProcessId)
        {
            var description = ProcessDescriber.Describe(processId);
            snapshot = snapshot with { AppProcessName = description.ImageName, AppName = description.DisplayName, ProcessId = processId };
        }

        var controlType = UiaSupport.Safe(() => focused.Current.ControlType);
        var role = UiaSupport.ControlTypeName(controlType);
        var isSecure = UiaSupport.Safe(() => focused.Current.IsPassword);
        var valuePattern = UiaSupport.ValuePatternOf(focused);
        var textPattern = UiaSupport.TextPatternOf(focused);
        var isEditable = IsEditable(focused, controlType, valuePattern, textPattern);
        // A terminal reports its text area as read-only, yet it takes typing and Ctrl+V: it is a place
        // for dictated words (2026-10-28: right Alt in Windows Terminal said "no text box").
        var isTerminal = snapshot.AppProcessName is { } processName && LiveTypingExclusions.TerminalProcessNames.Contains(processName);

        snapshot = snapshot with
        {
            Role = role,
            IsSecure = isSecure,
            IsEditable = (isEditable || isTerminal) && !isSecure,
            // Progressive dictation types into a rich editor (Word, Outlook, an Electron box) only on strong evidence.
            TakesKeystrokes = isEditable && !isSecure && !isTerminal && role is not null
                && FocusedFieldEditability.EditableWithEvidenceRoles.Contains(role) && TakesKeystrokes(focused, valuePattern, textPattern),
            Name = UiaSupport.Safe(() => focused.Current.Name),
            RuntimeId = UiaSupport.RuntimeIdString(focused),
        };
        // A terminal's scrollback is not a text box's value: nothing reads it as the words to edit.
        if (!snapshot.IsEditable || isTerminal) return snapshot;

        string? value = null;
        if (valuePattern is not null) value = UiaSupport.Safe(() => valuePattern.Current.Value);
        if (value is null && textPattern is not null) value = UiaSupport.Safe(() => textPattern.DocumentRange.GetText(MaximumValueCharacters));
        if (value is not null && value.Length > MaximumValueCharacters) value = value[..MaximumValueCharacters];

        string? selectedText = null;
        int? selectionStart = null, selectionLength = null;
        if (textPattern is not null)
        {
            var selection = UiaSupport.Safe(() => textPattern.GetSelection());
            if (selection is { Length: > 0 })
            {
                var range = selection[0];
                var text = UiaSupport.Safe(() => range.GetText(MaximumValueCharacters));
                if (!string.IsNullOrEmpty(text)) selectedText = text;
                selectionLength = text?.Length ?? 0;
                selectionStart = UiaSupport.Safe<int?>(() =>
                {
                    var before = textPattern.DocumentRange.Clone();
                    before.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
                    return before.GetText(MaximumValueCharacters).Length;
                });
            }
        }
        return snapshot with { Value = value, SelectedText = selectedText, SelectionStart = selectionStart, SelectionLength = selectionLength };
    }

    /// <summary>
    /// Edit (not read-only), an editable ComboBox, a Document only with evidence (a writable value, text
    /// not reported read-only, or an editable ancestor: a web page with nothing clicked is not a text
    /// box), and — for Electron and web apps that focus a generic element — a writable value or an
    /// editable ancestor within six levels. The rules are Core's FocusedFieldEditability.
    /// </summary>
    private static bool IsEditable(AutomationElement element, ControlType? controlType, ValuePattern? valuePattern, TextPattern? textPattern) =>
        FocusedFieldEditability.IsEditable(
            UiaSupport.ControlTypeName(controlType),
            valuePattern is not null,
            () => ValueIsWritable(valuePattern),
            () => TextAccessOf(textPattern),
            () => HasEditableAncestor(element));

    private static bool ValueIsWritable(ValuePattern? valuePattern) =>
        valuePattern is not null && UiaSupport.Safe(() => !valuePattern.Current.IsReadOnly);

    /// <summary>UIA's IsReadOnly text attribute over the whole document: a page says read-only (or mixed,
    /// with a box somewhere on it), an editor says writable.</summary>
    private static DocumentTextAccess TextAccessOf(TextPattern? textPattern)
    {
        if (textPattern is null) return DocumentTextAccess.NotReported;
        var value = UiaSupport.Safe(() => textPattern.DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute));
        if (value is bool isReadOnly) return isReadOnly ? DocumentTextAccess.ReadOnly : DocumentTextAccess.Writable;
        return value is not null && value == TextPattern.MixedAttributeValue ? DocumentTextAccess.Mixed : DocumentTextAccess.NotReported;
    }

    /// <summary>
    /// Strong evidence that a rich element takes keystrokes: a writable value, its text reported writable, or an Edit or a
    /// Document reported writable among its ancestors. A document that says nothing (NotReported) is enough for a paste,
    /// not for keystrokes: in a web page with nothing clicked, letters can be shortcuts.
    /// </summary>
    private static bool TakesKeystrokes(AutomationElement element, ValuePattern? valuePattern, TextPattern? textPattern)
    {
        if (ValueIsWritable(valuePattern) || TextAccessOf(textPattern) == DocumentTextAccess.Writable) return true;
        var walker = TreeWalker.ControlViewWalker;
        var current = element;
        for (var level = 0; level < 6; level++)
        {
            var parent = UiaSupport.Safe(() => walker.GetParent(current));
            if (parent is null || parent == AutomationElement.RootElement) return false;
            var parentType = UiaSupport.Safe(() => parent.Current.ControlType);
            if (parentType == ControlType.Edit) return true;
            if (parentType == ControlType.Document)
                return ValueIsWritable(UiaSupport.ValuePatternOf(parent)) || TextAccessOf(UiaSupport.TextPatternOf(parent)) == DocumentTextAccess.Writable;
            current = parent;
        }
        return false;
    }

    /// <summary>
    /// The text just before the caret of <paramref name="target"/>, while it still has the focus: its TextPattern (or its
    /// nearest ancestor's), the selection's start moved back by up to <paramref name="maximumCharacters"/> characters.
    /// Null when unknown (no TextPattern, no caret, another element focused, a password field).
    /// </summary>
    private static string? ReadTextBeforeCaret(FocusedTextTarget target, int maximumCharacters)
    {
        var focused = UiaSupport.Safe(() => AutomationElement.FocusedElement);
        if (focused is null || UiaSupport.Safe(() => focused.Current.IsPassword)) return null;
        var processId = UiaSupport.Safe(() => focused.Current.ProcessId);
        if (processId != target.ProcessId || UiaSupport.RuntimeIdString(focused) != target.RuntimeId) return null;
        var walker = TreeWalker.ControlViewWalker;
        var element = focused;
        TextPattern? textPattern = null;
        for (var level = 0; level < 4 && element is not null; level++)
        {
            textPattern = UiaSupport.TextPatternOf(element);
            if (textPattern is not null) break;
            var current = element;
            element = UiaSupport.Safe(() => walker.GetParent(current));
            if (element == AutomationElement.RootElement) element = null;
        }
        if (textPattern is null) return null;
        return UiaSupport.Safe<string?>(() =>
        {
            var selection = textPattern.GetSelection();
            if (selection is not { Length: > 0 }) return null;
            var before = selection[0].Clone();
            before.MoveEndpointByRange(TextPatternRangeEndpoint.End, before, TextPatternRangeEndpoint.Start);
            before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -maximumCharacters);
            return before.GetText(maximumCharacters + 8);
        });
    }

    /// <summary>An Edit, or a Document that takes typing, within six levels: a generic element inside a
    /// read-only page is not in a text box.</summary>
    private static bool HasEditableAncestor(AutomationElement element)
    {
        var walker = TreeWalker.ControlViewWalker;
        var current = element;
        for (var level = 0; level < 6; level++)
        {
            var parent = UiaSupport.Safe(() => walker.GetParent(current));
            if (parent is null || parent == AutomationElement.RootElement) return false;
            var parentType = UiaSupport.Safe(() => parent.Current.ControlType);
            if (parentType == ControlType.Edit) return true;
            if (parentType == ControlType.Document)
            {
                return FocusedFieldEditability.DocumentTakesText(ValueIsWritable(UiaSupport.ValuePatternOf(parent)),
                                                                 TextAccessOf(UiaSupport.TextPatternOf(parent)));
            }
            current = parent;
        }
        return false;
    }

    // ------------------------------------------------------------------ live typing target

    private static FocusedTextTarget? ReadFocusedTextTarget()
    {
        var focused = UiaSupport.Safe(() => AutomationElement.FocusedElement);
        if (focused is null) return null;
        var processId = UiaSupport.Safe(() => focused.Current.ProcessId);
        if (processId == 0) return null;
        return new FocusedTextTarget
        {
            ProcessId = processId,
            RuntimeId = UiaSupport.RuntimeIdString(focused),
            Role = UiaSupport.ControlTypeName(UiaSupport.Safe(() => focused.Current.ControlType)),
            IsSecure = UiaSupport.Safe(() => focused.Current.IsPassword),
            AppProcessName = ProcessDescriber.ImageName(processId),
            NativeElement = focused,
        };
    }

    // ------------------------------------------------------------------ selection

    private static string? ReadSelectedText()
    {
        var focused = UiaSupport.Safe(() => AutomationElement.FocusedElement);
        if (focused is null) return null;
        if (UiaSupport.Safe(() => focused.Current.IsPassword)) return null;
        if (UiaSupport.Safe(() => focused.Current.ProcessId) == Environment.ProcessId) return null;
        var textPattern = UiaSupport.TextPatternOf(focused);
        if (textPattern is null) return null;
        var selection = UiaSupport.Safe(() => textPattern.GetSelection());
        if (selection is not { Length: > 0 }) return null;
        // A little more than the cap so the "…" is honest.
        var text = UiaSupport.Safe(() => selection[0].GetText(SelectedTextLimits.MaximumCharacters * 4));
        return SelectedTextLimits.Tidied(text);
    }

    // ------------------------------------------------------------------ tree walks

    private static AutomationElement? ForegroundWindowElement()
    {
        var foreground = GetForegroundWindow();
        if (foreground == 0) return null;
        return UiaSupport.Safe(() => AutomationElement.FromHandle(foreground));
    }

    private static IReadOnlyList<string> ReadNearbyTerms(int limit)
    {
        var window = ForegroundWindowElement();
        if (window is null) return [];
        var request = UiaSupport.WalkCacheRequest();
        var root = UiaSupport.Safe(() => window.GetUpdatedCache(request));
        if (root is null) return [];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var terms = new List<string>();
        var visited = 0;
        var stopwatch = Stopwatch.StartNew();
        void Walk(AutomationElement node, int depth)
        {
            if (depth >= 10 || visited >= 400 || terms.Count >= limit || stopwatch.Elapsed > TreeWalkBudget) return;
            visited++;
            foreach (var property in new[] { AutomationElement.NameProperty, AutomationElement.HelpTextProperty })
            {
                var text = UiaSupport.Cached<string>(node, property)?.Trim();
                if (text is null || text.Length < 2 || text.Length > 60 || !text.Any(char.IsLetter)) continue;
                if (seen.Add(text)) terms.Add(text);
            }
            foreach (var child in UiaSupport.CachedChildren(node, request, limit: 60))
            {
                Walk(child, depth + 1);
                if (visited >= 400 || terms.Count >= limit) return;
            }
        }
        Walk(root, 0);
        return terms;
    }

    private static IReadOnlyList<AccessibleControl> ReadCaptionedControls()
    {
        var window = ForegroundWindowElement();
        if (window is null) return [];
        var request = UiaSupport.WalkCacheRequest();
        var root = UiaSupport.Safe(() => window.GetUpdatedCache(request));
        if (root is null) return [];

        var candidates = new List<AccessibleControl>();
        var queue = new Queue<(AutomationElement Element, int Depth, IReadOnlyList<string> ContainerTitles)>();
        queue.Enqueue((root, 0, []));
        var visited = 0;
        var stopwatch = Stopwatch.StartNew();
        while (queue.Count > 0 && visited < 600 && stopwatch.Elapsed < TreeWalkBudget)
        {
            var (element, depth, containerTitles) = queue.Dequeue();
            visited++;
            var role = UiaSupport.ControlTypeName(UiaSupport.Cached<ControlType>(element, AutomationElement.ControlTypeProperty));
            var caption = FirstNonEmpty(
                UiaSupport.Cached<string>(element, AutomationElement.NameProperty),
                UiaSupport.Cached<string>(element, AutomationElement.HelpTextProperty),
                UiaSupport.Cached<string>(element, ValuePattern.ValueProperty));

            if (caption.Length > 0 && !UiaSupport.Cached<bool>(element, AutomationElement.IsOffscreenProperty))
            {
                var bounds = UiaSupport.ToPixelRect(UiaSupport.Cached<System.Windows.Rect>(element, AutomationElement.BoundingRectangleProperty));
                if (!bounds.IsEmpty) candidates.Add(new AccessibleControl(role, caption, containerTitles, bounds));
            }

            if (depth >= 12) continue;
            // A captioned group is the row or section its children sit in; the three nearest tell two identical buttons apart.
            IReadOnlyList<string> childContainerTitles = caption.Length == 0 || ActionableRoles.Contains(role)
                ? containerTitles
                : new[] { caption }.Concat(containerTitles).Take(3).ToArray();
            foreach (var child in UiaSupport.CachedChildren(element, request))
            {
                queue.Enqueue((child, depth + 1, childContainerTitles));
                if (stopwatch.Elapsed >= TreeWalkBudget) break;
            }
        }
        return candidates;
    }

    // ------------------------------------------------------------------ password fields (screen privacy)

    private static IReadOnlyList<PixelRect> ReadFocusedPasswordField()
    {
        var focused = UiaSupport.Safe(() => AutomationElement.FocusedElement);
        if (focused is null || !UiaSupport.Safe(() => focused.Current.IsPassword)) return [];
        var bounds = UiaSupport.ToPixelRect(UiaSupport.Safe(() => focused.Current.BoundingRectangle));
        return bounds.IsEmpty ? [] : [bounds];
    }

    private static IReadOnlyList<PixelRect> ReadPasswordFieldsInForegroundWindow()
    {
        var window = ForegroundWindowElement();
        if (window is null) return [];
        var request = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.None };
        request.Add(AutomationElement.BoundingRectangleProperty);
        request.Add(AutomationElement.IsOffscreenProperty);
        var condition = new PropertyCondition(AutomationElement.IsPasswordProperty, true);
        AutomationElementCollection? found;
        using (request.Activate())
        {
            found = UiaSupport.Safe(() => window.FindAll(TreeScope.Descendants, condition));
        }
        if (found is null) return [];
        var fields = new List<PixelRect>();
        foreach (AutomationElement field in found)
        {
            if (UiaSupport.Cached<bool>(field, AutomationElement.IsOffscreenProperty)) continue;
            var bounds = UiaSupport.ToPixelRect(UiaSupport.Cached<System.Windows.Rect>(field, AutomationElement.BoundingRectangleProperty));
            if (!bounds.IsEmpty) fields.Add(bounds);
            if (fields.Count >= MaximumPasswordFields) break;
        }
        return fields;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        }
        return string.Empty;
    }
}
