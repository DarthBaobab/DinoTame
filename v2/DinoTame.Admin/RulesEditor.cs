using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using DinoTame.Core;

namespace DinoTame.Admin;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RuleField(string label, string description, string unit, int minimum, int maximum,
    Func<Rules, int> read, Func<Rules, int, Rules> write) : Observable
{
    private string text = "";
    public string Label { get; } = label;
    public string Description { get; } = description;
    public string Unit { get; } = unit;
    public int Minimum { get; } = minimum;
    public int Maximum { get; } = maximum;
    public string Range => $"{Minimum}–{Maximum} {Unit}";
    public string Value
    {
        get => text;
        set
        {
            if (text == value) return;
            text = value;
            Notify();
            Notify(nameof(Error));
            Notify(nameof(HasError));
            Notify(nameof(HelpText));
        }
    }
    public bool TryRead(out int value) => int.TryParse(Value, out value) && value >= Minimum && value <= Maximum;
    public string Error => TryRead(out _) ? "" : $"Ganze Zahl von {Minimum} bis {Maximum} eingeben.";
    public bool HasError => Error.Length > 0;
    public string HelpText => HasError ? Error : $"{Description} Erlaubt: {Range}.";
    public int Read(Rules rules) => read(rules);
    public Rules Apply(Rules rules) => TryRead(out int value) ? write(rules, value)
        : throw new InvalidOperationException(Error);
}

public sealed record RuleGroup(string Title, string Description, IReadOnlyList<RuleField> Fields);

public sealed class RulesEditor : Observable
{
    private Rules baseline = new();
    private bool updating;
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public IReadOnlyList<RuleGroup> Groups { get; } = new[]
    {
        new RuleGroup("Bosskampf", "Skalierung nach eindeutigen Spielern im Team.", new[]
        {
            new RuleField("Referenzspieler", "Bis zu dieser Spielerzahl gilt das Grund-Bossleben.", "Spieler", 1, 1000,
                r => r.ReferencePlayers, (r, v) => r with { ReferencePlayers = v }),
            new RuleField("Dinos pro Spieler", "Maximale Anzahl angemeldeter Dinos je Spieler.", "Dinos", 1, 50,
                r => r.DinosPerPlayer, (r, v) => r with { DinosPerPlayer = v }),
            new RuleField("Dinos pro Bosskampf", "Gesamtlimit für alle Spieler ab der nächsten Bossanmeldung.", "Dinos", 1, 250,
                r => r.BossDinoLimit, (r, v) => r with { BossDinoLimit = v }),
            new RuleField("Zusätzliches Bossleben", "Zuwachs je weiterer voller Referenzgruppe; anteilig je Spieler.", "%", 0, 100,
                r => r.ExtraHpPercent, (r, v) => r with { ExtraHpPercent = v })
        }),
        new RuleGroup("Regeneration", "Heilung und Wiederbelebung anhand der Zuschauerzeit aus Streamer.bot.", new[]
        {
            new RuleField("Eierpaste pro Live-Stunde", "Je 60 neue Zuschauer-Minuten. 0 deaktiviert die Auszahlung.", "Eierpaste", 0, 10000,
                r => r.HourlyPaste, (r, v) => r with { HourlyPaste = v }),
            new RuleField("Heilung pro Zuschauerstunde", "Heilt lebende Dinos. Mit 0 wird diese Heilung deaktiviert.", "%", 0, 100,
                r => r.HourlyHealing, (r, v) => r with { HourlyHealing = v }),
            new RuleField("Heilung pro Fleisch", "Heilung je verbrauchter Einheit Fleisch.", "%", 1, 100,
                r => r.MeatHealing, (r, v) => r with { MeatHealing = v }),
            new RuleField("Wiederbelebung nach", "Benötigte Zuschauerzeit für die Wiederbelebung mit vollem Leben.", "Stunden", 1, 720,
                r => r.ReviveHours, (r, v) => r with { ReviveHours = v })
        }),
        new RuleGroup("Erfahrung", "XP-Kurve und zusätzlich erreichbare Erfahrungslevel.", new[]
        {
            new RuleField("XP für das erste Level", "Startwert für das erste Erfahrungslevel nach der Zähmung.", "XP", 1, 10000,
                r => r.FirstLevelXp, (r, v) => r with { FirstLevelXp = v }),
            new RuleField("XP-Anstieg pro Level", "Erhöht den XP-Bedarf mit jedem erreichten Erfahrungslevel.", "%", 0, 10,
                r => r.GrowthPercent, (r, v) => r with { GrowthPercent = v }),
            new RuleField("Maximale Erfahrungslevel", "Zusätzliche Level über dem Zähmlevel. Erreichte Level bleiben erhalten.", "Level", 1, 100,
                r => r.LevelLimit, (r, v) => r with { LevelLimit = v })
        })
    };

    public IReadOnlyList<RuleField> Fields { get; }
    public bool IsValid => Fields.All(f => !f.HasError);
    public bool HasChanges => Fields.Any(f => !f.TryRead(out int value) || value != f.Read(baseline));
    public string ChangeSummary => !IsValid ? "Eingaben prüfen · Änderungen noch nicht gespeichert"
        : HasChanges ? "Ungespeicherte Änderungen" : "Keine ungespeicherten Änderungen";
    public string BossPreview => Current is Rules r
        ? string.Join(Environment.NewLine, new[] { 5, 10, 20 }.Select(n => $"{n} Spieler: {r.BossMultiplier(n).ToString("P0", German)}"))
        : "Vorschau nach gültiger Eingabe verfügbar.";
    public string HealingPreview => Current is Rules r
        ? $"30 Min. Zuschauerzeit: +{(r.HourlyHealing / 2m).ToString(German)} %\n1 Fleisch: +{r.MeatHealing} % Leben\nWiederbelebung: {r.ReviveHours} Stunden"
        : "Bitte die markierten Felder korrigieren.";
    public string XpPreview => Current is Rules r
        ? $"Erstes Level: {r.RequiredXp(0).ToString("N0", German)} XP\nLetztes Level: {r.RequiredXp(r.LevelLimit - 1).ToString("N0", German)} XP\nMaximal +{r.LevelLimit} Level zum Zähmlevel"
        : "Bitte die markierten Felder korrigieren.";
    public Rules? Current => IsValid ? Fields.Aggregate(new Rules(), (rules, input) => input.Apply(rules)) : null;

    public RulesEditor()
    {
        Fields = Groups.SelectMany(g => g.Fields).ToArray();
        foreach (var field in Fields)
            field.PropertyChanged += (_, e) => { if (!updating && e.PropertyName == nameof(RuleField.Value)) Refresh(); };
        Load(new Rules());
    }

    public void Load(Rules rules)
    {
        rules.Validate();
        baseline = rules;
        Show(rules);
    }

    public void ResetDefaults() => Show(new Rules());

    private void Show(Rules rules)
    {
        updating = true;
        try
        {
            foreach (var field in Fields) field.Value = field.Read(rules).ToString(CultureInfo.CurrentCulture);
        }
        finally { updating = false; }
        Refresh();
    }

    private void Refresh()
    {
        Notify(nameof(IsValid));
        Notify(nameof(HasChanges));
        Notify(nameof(ChangeSummary));
        Notify(nameof(Current));
        Notify(nameof(BossPreview));
        Notify(nameof(HealingPreview));
        Notify(nameof(XpPreview));
    }
}
