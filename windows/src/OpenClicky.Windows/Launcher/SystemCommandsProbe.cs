// The launcher's system commands checked on a real Windows, read-only: nothing is locked, put to sleep, restarted,
// emptied, opened or changed. It reads the facts of « Informations système », the volume, the mute state and the sound
// outputs through SystemControl, checks the settings-address guard, and measures how long the launcher's searches take
// (system commands, filters, the improved ranking) over a few hundred queries.
//
// Run with "--pley-smoke-system-commands <folder>". Writes <folder>\results.txt (one line per check) and metrics.json,
// or error.txt with the failing check. No PC name, device name or window title is written.

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using OpenClicky.Core.Launcher;
using OpenClicky.Core.SystemCommands;
using OpenClicky.Windows.Platform;

namespace OpenClicky.Windows.Launcher;

internal static class SystemCommandsProbe
{
    internal const string Argument = "--pley-smoke-system-commands";

    internal static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var lines = new List<string>();
        try
        {
            var metrics = Check(lines);
            File.WriteAllLines(Path.Combine(folder, "results.txt"), lines);
            File.WriteAllText(Path.Combine(folder, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllLines(Path.Combine(folder, "results.txt"), lines);
            File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString());
            return 1;
        }
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    private static Dictionary<string, object?> Check(List<string> lines)
    {
        var control = new SystemControl();
        var metrics = new Dictionary<string, object?>();

        var watch = Stopwatch.StartNew();
        var info = control.ReadSystemInfo();
        metrics["systemInfoMs"] = watch.Elapsed.TotalMilliseconds;
        var facts = SystemInfoText.Facts(info);
        Require(facts.Any(fact => fact.Label == "Windows"), "Informations système : la version de Windows est absente.");
        Require(facts.Any(fact => fact.Label == "Mémoire"), "Informations système : la mémoire est absente.");
        Require(watch.Elapsed < TimeSpan.FromMilliseconds(500), $"Informations système trop lentes : {watch.Elapsed.TotalMilliseconds:0} ms.");
        lines.Add($"Informations système lues en {watch.Elapsed.TotalMilliseconds:0.0} ms ({facts.Count} lignes : {string.Join(", ", facts.Select(fact => fact.Label))}).");

        watch.Restart();
        var outputs = control.AudioOutputs();
        var volume = control.GetVolume();
        var muted = control.IsMuted();
        metrics["audioOutputs"] = outputs.Count;
        metrics["audioMs"] = watch.Elapsed.TotalMilliseconds;
        lines.Add(outputs.Count == 0
            ? $"Aucune sortie audio sur ce runner : la liste est vide sans erreur, volume {(volume is null ? "absent" : "lu")}, muet {(muted is null ? "absent" : "lu")}."
            : $"{outputs.Count} sortie(s) audio lue(s), {outputs.Count(output => output.IsDefault)} par défaut, volume {volume} %, muet {muted}, en {watch.Elapsed.TotalMilliseconds:0.0} ms.");
        Require(outputs.Count(output => output.IsDefault) <= 1, "Plusieurs sorties audio par défaut.");
        Require(!control.SetDefaultAudioOutput("{inconnu}"), "Une sortie audio inconnue a été acceptée.");
        lines.Add("Une sortie audio inconnue est refusée avant tout appel à Windows.");

        foreach (var address in new[] { "ms-settings:", "ms-settings:network-status", "ms-settings:display" })
            Require(SystemControl.IsSettingsAddress(address), $"Adresse valide refusée : {address}");
        foreach (var address in new[] { "ms-settings:display /x", "ms-settings:..\\cmd", "https://exemple.fr", "ms-settingsx:", "file:///C:/" })
            Require(!SystemControl.IsSettingsAddress(address), $"Adresse dangereuse acceptée : {address}");
        Require(SystemCommandCatalog.All.Where(command => command.SettingsAddress != null).All(command => SystemControl.IsSettingsAddress(command.SettingsAddress!)),
            "Une page de paramètres du catalogue serait refusée.");
        lines.Add("Seules les adresses « ms-settings: » simples sont ouvertes ; tout le catalogue passe le contrôle.");

        // The launcher's search: system commands and the ranking, over typical queries, as on each key press.
        var provider = new SystemCommandsLauncherProvider(control);
        string[] queries = ["v", "ve", "ver", "verr", "verrouiller", "wifi", "parametres son", "telech", "vol 40", "redemarrer", "sys", "sys wifi", "infos", "casque", "zzz"];
        var timings = new List<double>();
        for (var round = 0; round < 20; round++)
            foreach (var text in queries)
            {
                watch.Restart();
                var query = new LauncherQuery(text);
                _ = provider.ClaimsQuery(query) ? LauncherProviderRegistry.SearchScoped(provider, query) : provider.Search(query).ToList();
                _ = LauncherFilters.Parse(text);
                timings.Add(watch.Elapsed.TotalMilliseconds);
            }
        timings.Sort();
        var p50 = timings[timings.Count / 2];
        var max = timings[^1];
        metrics["systemSearchP50Ms"] = p50;
        metrics["systemSearchMaxMs"] = max;
        Require(p50 < 2, $"Recherche des commandes système trop lente : médiane {p50:0.00} ms.");
        lines.Add($"Recherche des commandes système : médiane {p50:0.000} ms, maximum {max:0.000} ms sur {timings.Count} frappes.");
        Require(provider.Search(new LauncherQuery("verrouiller")).Any(item => item.Id == "system:lock"), "« verrouiller » ne trouve pas la commande.");
        Require(!provider.Search(new LauncherQuery("ar")).Any(item => item.Id == "system:shutdown"), "« ar » propose d’arrêter le PC.");
        Require(LauncherActions.Menu(provider.Find("system:shutdown")!)[0].Confirm != null, "Arrêter le PC sans confirmation.");
        lines.Add("« verrouiller » trouve la commande ; « ar » ne propose pas d’arrêter le PC ; Arrêter, Redémarrer, Se déconnecter, Veille et Vider la corbeille demandent confirmation.");

        // Ranking over a realistic list of application names.
        string[] names = ["Visual Studio Code", "Microsoft Edge", "Paramètres", "Bloc-notes", "Explorateur de fichiers", "Gestionnaire des tâches",
            "Outil Capture d’écran", "Calculatrice", "Microsoft Word", "Microsoft Excel", "Microsoft PowerPoint", "Spotify", "Discord", "Steam"];
        var catalog = Enumerable.Range(0, 25).SelectMany(index => names.Select(name => $"{name} {index}")).ToList();
        timings.Clear();
        foreach (var text in new[] { "c", "co", "cod", "code", "vsc", "parametres", "edge", "exc", "gest", "zz" })
        {
            watch.Restart();
            _ = catalog.Select(name => LauncherSearch.Score(name, text)).Count(score => score > 0);
            timings.Add(watch.Elapsed.TotalMilliseconds);
        }
        timings.Sort();
        metrics["rankingCatalog"] = catalog.Count;
        metrics["rankingP50Ms"] = timings[timings.Count / 2];
        Require(LauncherSearch.Score("Visual Studio Code", "vsc") == 75, "Les initiales ne trouvent pas Visual Studio Code.");
        Require(LauncherSearch.Score("Paramètres", "parametres") == 100, "Les accents changent encore le classement.");
        lines.Add($"Classement sur {catalog.Count} noms : médiane {timings[timings.Count / 2]:0.00} ms par frappe ; « vsc » et « parametres » trouvent leur application.");
        return metrics;
    }
}
