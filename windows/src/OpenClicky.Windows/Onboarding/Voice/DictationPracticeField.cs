// Le champ d’entraînement de l’étape « Parlez au lieu de taper » (0.14, mission D) : un vrai champ de texte qui
// reçoit la dictée de PleyCompanion par sa cible interne (Dictation/InAppDictationTarget, mission B), segment par
// segment, sans frappe simulée ni presse-papiers. Chaque segment reçu vient d’une prise du microphone : c’est ce qui
// distingue une vraie dictée d’un texte tapé au clavier.
//
// Les segments s’insèrent au curseur, sans jamais remplacer une sélection ni ce que la personne a écrit elle-même.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OpenClicky.Core.Dictation;
using OpenClicky.Core.Onboarding.Voice;

namespace OpenClicky.Windows.Onboarding.Voice;

internal sealed class DictationPracticeField : TextBox, IInAppDictationTarget
{
    /// <summary>Le nom d’automatisation du champ (sonde de la CI, lecteurs d’écran, tests d’interface).</summary>
    public const string AutomationIdValue = "PleyDictationPractice";

    private volatile bool focused;
    private Guid lastTake;

    public DictationPracticeField()
    {
        AcceptsReturn = true;
        TextWrapping = TextWrapping.Wrap;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        MinHeight = 112;
        MaxHeight = 220;
        Tag = "Cliquez ici, puis maintenez la touche de dictée et parlez…";
        SetResourceReference(StyleProperty, "Pley.Field");
        AutomationProperties.SetAutomationId(this, AutomationIdValue);
        AutomationProperties.SetName(this, VoiceStepTexts.PracticeFieldName);
        GotKeyboardFocus += (_, _) => focused = true;
        LostKeyboardFocus += (_, _) => focused = false;
    }

    /// <summary>Un segment dicté vient d’être écrit dans le champ (sur le fil de l’interface).</summary>
    public event Action<DictatedSegment>? Dictated;

    /// <summary>Lu par la dictée au début d’une prise, depuis n’importe quel fil.</summary>
    public bool HasKeyboardFocus => focused;

    public void Insert(DictatedSegment segment)
    {
        if (Dispatcher.CheckAccess()) Write(segment);
        else Dispatcher.InvokeAsync(() => Write(segment));
    }

    /// <summary>Écrit un segment au curseur. Public pour la sonde de la CI, qui rejoue une dictée enregistrée.</summary>
    internal void Write(DictatedSegment segment)
    {
        if (segment.Text.Length == 0) return;
        var firstOfTake = segment.TakeId != lastTake;
        lastTake = segment.TakeId;
        // Une sélection n’est jamais remplacée : le texte s’écrit après elle.
        var caret = Math.Clamp(SelectionStart + SelectionLength, 0, Text.Length);
        var text = DictationPractice.JoinAtCaret(Text[..caret], segment.Text, firstOfTake);
        Select(caret, 0);
        SelectedText = text;
        Select(caret + text.Length, 0);
        ScrollToEnd();
        Dictated?.Invoke(segment);
    }
}
