# Dictée en temps réel : Voxtral recommandé et insertion progressive

Mission B de la refonte UX de la 0.14 (demande de Pierre du 4 décembre 2026). Deux changements liés :

1. **Voxtral Mini 4B Realtime Q4_K_M** (environ 2,83 Go, par transcribe.cpp) devient le modèle de reconnaissance recommandé.
2. **Insertion progressive** : les mots s’écrivent dans l’application en face pendant que la personne parle, par groupes de mots que le moteur a validés, au lieu d’arriver d’un bloc au relâchement de la touche.

## 1. Le modèle recommandé

Source unique : `Core/Speech/RecommendedDictation.cs`. L’accueil (mission D) et la page des modèles lisent ces valeurs.

| Valeur | Contenu |
|---|---|
| `ModelId` | `voxtral-mini-4b-realtime-2602-gguf--q4-k-m`, écrit tel quel dans `shell.json` (`parakeetModel`) |
| `CatalogEntryId`, `Quantization` | l’entrée Handy de Voxtral Realtime et sa quantification Q4_K_M |
| `DisplayName`, `SizeText` | « Voxtral Mini 4B Realtime », « 2,83 Go » |
| `LighterModelId`, `LighterDisplayName` | `parakeet-ultra`, « Parakeet Ultra » (465 Mio, plus rapide que le temps réel sur le processeur) |

Règles :

- **Catalogue.** `RecommendedDictation.Promote` place Voxtral Realtime en tête des recommandés (rang 0) et propose Q4_K_M au téléchargement. Handy proposait Q5_K_M au-delà de 2,5 Go. Les autres quantifications restent proposées, et les autres modèles restent dans le catalogue. Une licence qui n’autorise pas l’usage professionnel n’est jamais promue.
- **Parakeet Ultra** n’est plus marqué « Recommandé » dans les modèles intégrés. Dans les recommandations, il apparaît comme « Alternative plus légère » (`VoiceRecommendationRole.Lighter`).
- **Nouveaux profils seulement.** `IsUndecidedProfile` est vrai quand aucun moteur de dictée n’a été enregistré dans les préférences, que `parakeetModel` est vide et que `transcriptionProvider` est vide. Dans ce seul cas, la fin du téléchargement de Voxtral (`OnModelInstalled`) le sélectionne pour la dictée et l’écoute de l’assistant. Un choix enregistré n’est jamais remplacé, même Parakeet V3 par défaut.
- **Matériel.** `Assess(HardwareSnapshot)` lit l’estimation de mémoire de transcribe.cpp et répond en français :
  - confortable sur le GPU : recommandé ;
  - juste sur le GPU, ou processeur seul : recommandé, avec Parakeet Ultra proposé à côté et la raison (les mots peuvent arriver en retard sur le processeur) ;
  - mémoire insuffisante : Parakeet Ultra conseillé à sa place, avec la raison ;
  - matériel inconnu : rien n’est affirmé.

  Rien ne change tout seul. L’interface montre l’avis, la personne choisit.
- **La voix** recommandée reste Pocket TTS Estelle.

## 2. L’insertion progressive

### Réglage

« Insertion progressive pendant la dictée », page Dictée, première section. Préférence `dictation.progressiveInsertion` (`DictationSettings.ProgressiveInsertion`), **activée par défaut**. Désactivée, la dictée arrive d’un bloc au relâchement, comme avant pour Parakeet en français.

L’insertion progressive s’applique en mode Dictée seulement, hors aperçu avant insertion, hors applications « copie seulement » et hors prises gardées dans l’îlot. La dictée intelligente qui réécrit tout le texte (mode Éditer, correction par un modèle) garde son texte final : rien n’est écrit pendant la prise, rien n’est dupliqué, rien n’est écrasé.

### Quels mots sont écrits

- **Moteur en streaming (Voxtral Realtime).** Seuls les mots que le moteur a lui-même déclarés définitifs sont écrits : le texte « committed » de transcribe.cpp, jamais réécrit ensuite. Le texte « tentative » reste dans la bulle de l’orbe. La séparation entre les deux peut tomber au milieu d’un mot (« L’acc » + « ident ») : `EngineCommittedWords.Settled` garde seulement les mots entiers. Le dernier mot attend une espace, dans le texte validé ou au début du texte tentative. Une ponctuation seule ne suffit pas : « 3, » peut encore devenir « 3,14 », et « www. » une adresse.
- **Autres moteurs.** L’ancienne heuristique de stabilité (`StableWordCommitter`) reste utilisée, sauf pour un moteur sans streaming en français, qui peut corriger l’orthographe et la ponctuation à la passe finale. Ce cas garde le collage au relâchement.
- **Par segments.** Les mots sont écrits par groupes (`LivePhraseFormatter`), jamais caractère par caractère. Au relâchement, seul le reste est écrit : aucun doublon.
- **Typographie française.** L’espace avant « ? ! : ; » et après « « » est gardée ou ajoutée (espace fine insécable quand le formateur la produit). Un nombre, une adresse ou un raccourci dicté n’est pas coupé au milieu.

### Où les mots sont écrits

- **Champ de texte simple** (Edit, liste modifiable) : toujours accepté.
- **Éditeur riche** (document Word ou Outlook, éditeur web ou Electron) : accepté seulement sur preuve, lue à l’appui de la touche, que **cet élément précis** prend la frappe. `FocusedFieldSnapshot.TakesKeystrokes` exige une valeur modifiable, un texte annoncé modifiable, ou un ancêtre Edit ou Document modifiable. Le même identifiant UI Automation doit être retrouvé à chaque segment.
- **Jamais** dans un champ de mot de passe, un terminal ou une fenêtre de PleyCompanion (sauf la zone d’entraînement ci-dessous).

### Ce qui arrête l’insertion

Avant chaque segment :

- la fenêtre et l’élément au premier plan doivent être les mêmes qu’à l’appui ;
- aucune saisie sécurisée ne doit avoir commencé ;
- **le texte juste avant le curseur doit finir par ce qui a déjà été inséré.**

Une touche de modification tenue (Ctrl, Alt…) n’arrête rien : le segment attend et part avec le suivant, ou au relâchement.

Le dernier point compare les 24 dernières lettres et chiffres, sans casse ni accents : l’autocorrection de Word (’, majuscule, espace insécable) ne l’arrête pas. Un clic ailleurs dans le document ou une modification à la main l’arrêtent. Un segment qui n’est pas encore apparu (application occupée) est attendu jusqu’à 1,5 seconde ; le segment suivant n’est jamais écrit avant que le précédent soit visible juste avant le curseur. Une application qui n’expose pas son texte n’est pas bloquée, mais les contrôles de fenêtre et d’élément s’appliquent toujours.

Une fois arrêtée, l’insertion ne reprend pas dans la même prise. Le reste du texte **reste dans la bulle de l’orbe** (ouverte 45 secondes, bouton Coller) et dans l’historique, avec la raison (« Le focus a changé. Le reste est gardé dans la bulle »). Il ne va **jamais dans le presse-papiers**, qui reste celui de la personne.

Mêmes règles pour :

- **une annulation** : les mots déjà écrits restent et rien de plus n’est écrit ;
- **une erreur du moteur** : ce qui a été entendu mais pas écrit va dans la bulle et l’historique.

### API pour l’accueil (mission D)

Une zone de texte de PleyCompanion peut recevoir une dictée directement, sans frappe, presse-papiers ni UI Automation (`Core/Dictation/InAppDictationTarget.cs`) :

```csharp
public sealed record DictatedSegment(Guid TakeId, string Text, int WordCount, bool IsFinal);

public interface IInAppDictationTarget
{
    bool HasKeyboardFocus { get; }        // IsKeyboardFocusWithin et l’application au premier plan
    void Insert(DictatedSegment segment); // au curseur, tel quel (espace de tête comprise)
}

IDisposable registration = InAppDictationTargets.Register(box); // la dernière inscrite l’emporte
```

- La zone reçoit la prise seulement si PleyCompanion est au premier plan, que la zone a le focus clavier à l’appui, et en mode Dictée.
- Avec l’insertion progressive, chaque segment validé arrive pendant la prise (`IsFinal = false`), puis le reste au relâchement (`IsFinal = true`, jamais vide, absent s’il ne reste rien).
- Sinon, un seul `Insert` final contient toute la prise.
- Si la zone perd le focus, l’insertion s’arrête et le reste va dans la bulle.

Les deux membres de l’interface sont appelés sur le thread principal.

## 3. Vérifications

- **Tests Core** (`Dictation/ProgressiveInsertionTests.cs`, `DictationTakeControllerTests.cs`, `Speech/Catalog/HandyCatalogTests.cs`) : mots entiers validés, espaces françaises, continuité du curseur, éditeurs riches, aucun doublon au relâchement, modification à la main, application lente, mot de passe, annulation, zone d’entraînement, réglage et persistance, promotion de Voxtral, profils neufs ou existants.
- **Sonde Windows** (`--pley-smoke-voxtral`, workflow `windows-voxtral.yml`, sur le processeur du runner sans GPU) :
  - mémoire réelle du processus auxiliaire et de PleyCompanion (sans modèle, modèle chargé, pic en streaming, pic en lecture d’un bloc, pic pendant l’insertion, après déchargement) ;
  - adoption du modèle recommandé par un profil neuf ;
  - insertion de bout en bout avec le vrai contrôleur, le vrai hôte Windows et le vrai flux Voxtral : Bloc-notes, zone WPF multiligne, mot de passe, clic ailleurs, autre fenêtre devant, annulation, zone d’entraînement. Le presse-papiers est vérifié intact à chaque scénario.
- **À vérifier à la main par Pierre** : Word, Outlook, un navigateur (Edge ou Chrome, Gmail ou un formulaire), une longue dictée de plusieurs minutes, la mise en veille pendant une prise, avec et sans carte graphique.
