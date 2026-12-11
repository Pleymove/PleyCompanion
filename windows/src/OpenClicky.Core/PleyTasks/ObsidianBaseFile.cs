// An Obsidian « .base » file, read without Obsidian: its global filters, formulas and views. What PleyCompanion can't
// evaluate is listed in French (Incompatibilities) instead of being guessed: a view with such a filter is « non
// interprétable », and a base whose global filters can't be evaluated is not compatible (no task can be listed safely).
// The file is never rewritten by PleyCompanion, only created once by CreateDefault.

using System.Globalization;
using System.Text;

namespace OpenClicky.Core.PleyTasks;

/// <summary>A filter tree: « and », « or », « not » or one expression.</summary>
public abstract record BaseFilter
{
    public abstract bool Matches(BaseNoteContext context);
    public abstract IEnumerable<string> Properties();

    public sealed record All(IReadOnlyList<BaseFilter> Items) : BaseFilter
    {
        public override bool Matches(BaseNoteContext context) => Items.All(item => item.Matches(context));
        public override IEnumerable<string> Properties() => Items.SelectMany(item => item.Properties());
    }

    public sealed record Any(IReadOnlyList<BaseFilter> Items) : BaseFilter
    {
        public override bool Matches(BaseNoteContext context) => Items.Any(item => item.Matches(context));
        public override IEnumerable<string> Properties() => Items.SelectMany(item => item.Properties());
    }

    /// <summary>« not »: none of the items.</summary>
    public sealed record None(IReadOnlyList<BaseFilter> Items) : BaseFilter
    {
        public override bool Matches(BaseNoteContext context) => !Items.Any(item => item.Matches(context));
        public override IEnumerable<string> Properties() => Items.SelectMany(item => item.Properties());
    }

    public sealed record Expression(BaseExpression Value) : BaseFilter
    {
        public override bool Matches(BaseNoteContext context) => Value.IsTrue(context);
        public override IEnumerable<string> Properties() => Value.Properties();
    }

    public static BaseFilter Everything { get; } = new All([]);

    /// <summary>Reads a filter node; throws <see cref="BaseNotInterpretableException"/> for what can't be evaluated.</summary>
    public static BaseFilter Read(object? node, int depth = 0)
    {
        if (depth > 16) throw new BaseNotInterpretableException("Filtres trop imbriqués.");
        switch (node)
        {
            case null: return Everything;
            case string text: return new Expression(BaseExpression.Parse(text));
            case Dictionary<string, object?> map when map.Count == 1:
            {
                var (key, value) = map.First();
                var items = value switch
                {
                    List<object?> list => list.Select(item => Read(item, depth + 1)).ToList(),
                    null => [],
                    _ => [Read(value, depth + 1)],
                };
                return key switch
                {
                    "and" => new All(items),
                    "or" => new Any(items),
                    "not" => new None(items),
                    _ => throw new BaseNotInterpretableException($"Filtre « {key} » inconnu."),
                };
            }
            default: throw new BaseNotInterpretableException("Forme de filtre non reconnue.");
        }
    }
}

/// <summary>One view of a base.</summary>
public sealed record ObsidianBaseView(string Name, string Type, BaseFilter? Filter, string? Problem)
{
    public int? Limit { get; init; }
    public IReadOnlyList<(string Property, bool Descending)> Sort { get; init; } = [];
    public string? GroupBy { get; init; }
    public IReadOnlyList<string> Order { get; init; } = [];

    public bool IsInterpretable => Problem is null;
}

public sealed record ObsidianBaseFile(BaseFilter? Filter, IReadOnlyDictionary<string, BaseExpression> Formulas, IReadOnlyList<ObsidianBaseView> Views)
{
    public const long MaximumBytes = 256 * 1024;

    /// <summary>Why the global filters can't be evaluated, or null.</summary>
    public string? Problem { get; init; }

    /// <summary>Everything PleyCompanion can't interpret, French, one line each (formulas, views, view types).</summary>
    public IReadOnlyList<string> Incompatibilities { get; init; } = [];

    public bool IsCompatible => Problem is null && Filter is not null;

    /// <summary>The note properties the base uses (filters, columns, sort, grouping).</summary>
    public IReadOnlyList<string> Properties { get; init; } = [];

    /// <summary>View types PleyCompanion shows (its own list, table or columns by status); others are shown as a list.</summary>
    public static readonly IReadOnlySet<string> KnownTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "table", "list", "cards", "kanban", "board" };

    /// <summary>Reads a « .base » text. Never throws: an unreadable file gives a base with a Problem.</summary>
    public static ObsidianBaseFile Parse(string text)
    {
        object? root;
        try { root = MiniYaml.Parse(text); }
        catch (MiniYamlException)
        {
            return new ObsidianBaseFile(null, new Dictionary<string, BaseExpression>(), []) { Problem = "Ce fichier .base n’est pas un YAML lisible par PleyCompanion." };
        }
        if (root is null) root = new Dictionary<string, object?>();
        if (root is not Dictionary<string, object?> map)
            return new ObsidianBaseFile(null, new Dictionary<string, BaseExpression>(), []) { Problem = "Ce fichier .base n’a pas la forme attendue." };

        var incompatibilities = new List<string>();
        var properties = new List<string>();

        var formulas = new Dictionary<string, BaseExpression>(StringComparer.Ordinal);
        if (map.GetValueOrDefault("formulas") is Dictionary<string, object?> formulaMap)
        {
            foreach (var (name, value) in formulaMap)
            {
                try { formulas[name] = BaseExpression.Parse(value as string ?? ""); }
                catch (BaseNotInterpretableException error) { incompatibilities.Add($"Formule « {name} » : {error.Message}"); }
            }
        }

        BaseFilter? filter = null;
        string? problem = null;
        try
        {
            filter = BaseFilter.Read(map.GetValueOrDefault("filters"));
            filter = CheckFormulas(filter, formulas);
            properties.AddRange(filter.Properties());
        }
        catch (BaseNotInterpretableException error)
        {
            problem = $"Filtres de la base non interprétables : {error.Message}";
            incompatibilities.Add(problem);
        }

        var views = new List<ObsidianBaseView>();
        if (map.GetValueOrDefault("views") is List<object?> viewList)
        {
            var index = 0;
            foreach (var item in viewList)
            {
                index++;
                if (item is not Dictionary<string, object?> view) continue;
                var name = view.GetValueOrDefault("name") as string is { Length: > 0 } given ? given.Trim() : $"Vue {index}";
                var type = view.GetValueOrDefault("type") as string ?? "table";
                string? viewProblem = null;
                BaseFilter? viewFilter = null;
                try
                {
                    viewFilter = CheckFormulas(BaseFilter.Read(view.GetValueOrDefault("filters")), formulas);
                    properties.AddRange(viewFilter.Properties());
                }
                catch (BaseNotInterpretableException error)
                {
                    viewProblem = error.Message;
                    incompatibilities.Add($"Vue « {name} » : {error.Message}");
                }
                if (!KnownTypes.Contains(type))
                    incompatibilities.Add($"Vue « {name} » : la disposition « {type} » est affichée en liste.");
                var limit = view.GetValueOrDefault("limit") is string limitText && int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : (int?)null;
                var sort = ReadSort(view.GetValueOrDefault("sort"));
                var groupBy = view.GetValueOrDefault("groupBy") switch
                {
                    Dictionary<string, object?> group => group.GetValueOrDefault("property") as string,
                    string single => single,
                    _ => null,
                };
                var order = view.GetValueOrDefault("order") is List<object?> columns ? columns.OfType<string>().ToList() : [];
                properties.AddRange(order.Concat(sort.Select(s => s.Property)).Concat(groupBy is null ? [] : [groupBy]).Select(PropertyName).OfType<string>());
                views.Add(new ObsidianBaseView(name, type, viewFilter, viewProblem) { Limit = limit, Sort = sort, GroupBy = groupBy, Order = order });
            }
        }
        if (views.Count == 0) views.Add(new ObsidianBaseView("Toutes", "table", BaseFilter.Everything, null));

        return new ObsidianBaseFile(filter, formulas, views)
        {
            Problem = problem,
            Incompatibilities = incompatibilities,
            Properties = properties.Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }

    /// <summary>« note.statut » or « statut » → « statut »; « file.* » and « formula.* » → null.</summary>
    public static string? PropertyName(string key)
    {
        if (key.StartsWith("file.", StringComparison.Ordinal) || key.StartsWith("formula.", StringComparison.Ordinal)) return null;
        return key.StartsWith("note.", StringComparison.Ordinal) ? key[5..] : key;
    }

    private static IReadOnlyList<(string Property, bool Descending)> ReadSort(object? node)
    {
        if (node is not List<object?> list) return [];
        var result = new List<(string, bool)>();
        foreach (var item in list)
        {
            if (item is Dictionary<string, object?> entry && entry.GetValueOrDefault("property") is string property)
                result.Add((property, string.Equals(entry.GetValueOrDefault("direction") as string, "DESC", StringComparison.OrdinalIgnoreCase)));
            else if (item is string single) result.Add((single, false));
        }
        return result;
    }

    // A formula that could not be read makes any filter using it non interpretable.
    private static BaseFilter CheckFormulas(BaseFilter filter, IReadOnlyDictionary<string, BaseExpression> formulas)
    {
        void Walk(BaseFilter node)
        {
            switch (node)
            {
                case BaseFilter.All all: foreach (var item in all.Items) Walk(item); break;
                case BaseFilter.Any any: foreach (var item in any.Items) Walk(item); break;
                case BaseFilter.None none: foreach (var item in none.Items) Walk(item); break;
                case BaseFilter.Expression expression:
                    foreach (var name in FormulaNames(expression.Value.Source))
                        if (!formulas.ContainsKey(name)) throw new BaseNotInterpretableException($"la formule « {name} » n’est pas interprétable.");
                    break;
            }
        }
        Walk(filter);
        return filter;
    }

    private static IEnumerable<string> FormulaNames(string source)
    {
        var index = 0;
        while ((index = source.IndexOf("formula.", index, StringComparison.Ordinal)) >= 0)
        {
            index += "formula.".Length;
            var end = index;
            while (end < source.Length && (char.IsLetterOrDigit(source[end]) || source[end] is '_' or '-')) end++;
            if (end > index) yield return source[index..end];
        }
    }

    /// <summary>The Pley Tasks base PleyCompanion creates: task notes of <paramref name="taskFolder"/>, four views.</summary>
    public static string DefaultText(string taskFolder, PleyTaskFieldMap map)
    {
        static string Prop(string name) => $"note[\"{name.Replace("\"", "\\\"")}\"]";
        string Q(string expression) => MiniYaml.Quote(expression);
        var status = Prop(map.Status);
        var due = Prop(map.Due);
        var notFinished = $"{status} != \"terminée\" && {status} != \"annulée\"";
        var builder = new StringBuilder();
        builder.AppendLine("# Base créée par PleyCompanion (Pley Tasks). Une tâche = une note du dossier ci-dessous.");
        builder.AppendLine("# Vous pouvez modifier ce fichier dans Obsidian : PleyCompanion le relit sans jamais le réécrire.");
        builder.AppendLine("filters:");
        builder.AppendLine("  and:");
        builder.AppendLine($"    - {Q($"file.inFolder(\"{taskFolder}\")")}");
        builder.AppendLine("    - 'file.ext == \"md\"'");
        builder.AppendLine("properties:");
        foreach (var (label, property) in new[] { ("Statut", map.Status), ("Échéance", map.Due), ("Heure", map.DueTime), ("Priorité", map.Priority), ("Projet", map.Project), ("Rappel", map.Reminder) })
        {
            if (property is null) continue;
            builder.AppendLine($"  {MiniYaml.Quote("note." + property)}:");
            builder.AppendLine($"    displayName: {MiniYaml.Quote(label)}");
        }
        var columns = new[] { "file.name", "note." + map.Status, "note." + map.Due, map.DueTime is null ? null : "note." + map.DueTime, "note." + map.Priority, "note." + map.Project, "note." + map.Tags }
            .OfType<string>().Select(MiniYaml.Quote);
        var order = "[" + string.Join(", ", columns) + "]";
        builder.AppendLine("views:");
        builder.AppendLine("  - type: table");
        builder.AppendLine("    name: À faire");
        builder.AppendLine("    filters:");
        builder.AppendLine("      and:");
        builder.AppendLine($"        - {Q(notFinished)}");
        builder.AppendLine($"    order: {order}");
        builder.AppendLine("    sort:");
        builder.AppendLine($"      - property: {MiniYaml.Quote("note." + map.Due)}");
        builder.AppendLine("        direction: ASC");
        builder.AppendLine("  - type: table");
        builder.AppendLine("    name: Aujourd’hui");
        builder.AppendLine("    filters:");
        builder.AppendLine("      and:");
        builder.AppendLine($"        - {Q(notFinished)}");
        builder.AppendLine($"        - {Q($"{due} <= today()")}");
        builder.AppendLine($"    order: {order}");
        builder.AppendLine("  - type: table");
        builder.AppendLine("    name: Par statut");
        builder.AppendLine("    groupBy:");
        builder.AppendLine($"      property: {MiniYaml.Quote("note." + map.Status)}");
        builder.AppendLine("      direction: ASC");
        builder.AppendLine($"    order: {order}");
        builder.AppendLine("  - type: table");
        builder.AppendLine("    name: Terminées");
        builder.AppendLine("    filters:");
        builder.AppendLine("      or:");
        builder.AppendLine($"        - {Q($"{status} == \"terminée\"")}");
        builder.AppendLine($"        - {Q($"{status} == \"annulée\"")}");
        builder.AppendLine($"    order: {order}");
        return builder.ToString();
    }
}
