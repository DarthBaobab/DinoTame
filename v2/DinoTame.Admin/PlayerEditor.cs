using System.Globalization;
using DinoTame.Core;

namespace DinoTame.Admin;

public sealed class PlayerInput(string label, string hint, Func<string, string> validate) : Observable
{
    private string text = "";
    public string Label { get; } = label;
    public string Hint { get; } = hint;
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
    public string Error => validate(Value);
    public bool HasError => Error.Length > 0;
    public string HelpText => HasError ? Error : Hint;
}

public sealed class PlayerEditor : Observable
{
    private PlayerSnapshot? baseline;
    private bool updating;
    public PlayerInput Login { get; } = new("Login", "1–64 Zeichen: A–Z, a–z, 0–9 oder _.", value =>
        string.IsNullOrWhiteSpace(value) || value.Length > 64 || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')
            ? "Nur A–Z, a–z, 0–9 und _ verwenden (1–64 Zeichen)." : "");
    public PlayerInput DisplayName { get; } = new("Anzeigename", "1–128 Zeichen.", value =>
        string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Contains('\0')
            ? "Einen Anzeigenamen mit 1–128 Zeichen eingeben." : "");
    public PlayerInput EggPaste { get; } = Resource("Eierpaste");
    public PlayerInput Meat { get; } = Resource("Fleisch");
    public IReadOnlyList<PlayerInput> Fields { get; }
    public bool HasPlayer => baseline != null;
    public string TwitchUserId => baseline?.Player.TwitchUserId ?? "";
    public string Heading => baseline?.Player.DisplayName ?? "Spieler auswählen";
    public string RevisionText => baseline == null ? "" : $"Revision {baseline.Revision}";
    public string WatchTime => baseline == null ? "" : $"{baseline.Player.StreamerBotWatchMinutes.ToString("N0", CultureInfo.GetCultureInfo("de-DE"))} Minuten";
    public IReadOnlyList<Dino> Dinos => baseline?.Dinos ?? Array.Empty<Dino>();
    public string CollectionSummary => $"Dino-Sammlung · {Dinos.Count}";
    public bool HasDinos => Dinos.Count > 0;
    public bool IsValid => HasPlayer && Fields.All(input => !input.HasError);
    public bool CanSave => IsValid && HasChanges && baseline!.Revision < long.MaxValue;
    public bool HasChanges => baseline != null && (Login.Value != baseline.Player.Login
        || DisplayName.Value != baseline.Player.DisplayName
        || !long.TryParse(EggPaste.Value, out long paste) || paste != baseline.Player.EggPaste
        || !long.TryParse(Meat.Value, out long meat) || meat != baseline.Player.Meat);
    public string ChangeSummary => !HasPlayer ? "Noch kein Spieler geladen"
        : !IsValid ? "Eingaben prüfen · Änderungen noch nicht gespeichert"
        : HasChanges ? "Ungespeicherte Änderungen" : "Keine ungespeicherten Änderungen";

    public PlayerEditor()
    {
        Fields = new[] { Login, DisplayName, EggPaste, Meat };
        foreach (var input in Fields)
            input.PropertyChanged += (_, e) => { if (!updating && e.PropertyName == nameof(PlayerInput.Value)) Refresh(); };
    }

    public void Load(PlayerSnapshot snapshot)
    {
        snapshot.Validate();
        baseline = snapshot with { Dinos = snapshot.Dinos.ToArray() };
        updating = true;
        try
        {
            Login.Value = snapshot.Player.Login;
            DisplayName.Value = snapshot.Player.DisplayName;
            EggPaste.Value = snapshot.Player.EggPaste.ToString(CultureInfo.CurrentCulture);
            Meat.Value = snapshot.Player.Meat.ToString(CultureInfo.CurrentCulture);
        }
        finally { updating = false; }
        Notify(nameof(HasPlayer));
        Notify(nameof(TwitchUserId));
        Notify(nameof(Heading));
        Notify(nameof(RevisionText));
        Notify(nameof(WatchTime));
        Notify(nameof(Dinos));
        Notify(nameof(HasDinos));
        Notify(nameof(CollectionSummary));
        Refresh();
    }

    public UpdatePlayerRequest BuildUpdate()
    {
        if (!IsValid || baseline!.Revision == long.MaxValue)
            throw new InvalidOperationException("Bitte zuerst einen gültigen Spielerstand laden und die Eingaben prüfen.");
        return new UpdatePlayerRequest(baseline.Revision, Login.Value, DisplayName.Value,
            long.Parse(EggPaste.Value), long.Parse(Meat.Value), baseline.Dinos.ToArray());
    }

    private static PlayerInput Resource(string label) => new(label, "Ganze Zahl ab 0.", value =>
        long.TryParse(value, out long amount) && amount >= 0 ? "" : "Eine ganze Zahl von 0 bis 9223372036854775807 eingeben.");

    private void Refresh()
    {
        Notify(nameof(IsValid));
        Notify(nameof(HasChanges));
        Notify(nameof(CanSave));
        Notify(nameof(ChangeSummary));
    }
}
