using DinoTame.Admin;
using DinoTame.Core;

internal static class RulesEditorTests
{
    public static void Run()
    {
        var editor = new RulesEditor();
        Check(editor.IsValid && !editor.HasChanges && editor.Current == new Rules(), "Standardwerte");
        var reference = editor.Fields.Single(f => f.Label == "Referenzspieler");
        var notifications = new HashSet<string?>();
        editor.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
        reference.Value = "10";
        Check(editor.HasChanges && editor.Current?.ReferencePlayers == 10, "Geänderte Referenzspieler");
        Check(editor.BossPreview.Contains("10 Spieler: 100"), "Bossvorschau aktualisiert");
        Check(notifications.Contains(nameof(editor.BossPreview)) && notifications.Contains(nameof(editor.HasChanges)),
            "UI wird über Änderung und Vorschau informiert");
        reference.Value = "5";
        Check(!editor.HasChanges, "Zurück zum geladenen Wert");

        foreach (var input in editor.Fields)
        {
            string original = input.Value;
            foreach (string invalid in new[] { "", "abc", "1,5", "1.5", "99999999999999999999",
                (input.Minimum - 1).ToString(), (input.Maximum + 1).ToString() })
            {
                input.Value = invalid;
                Check(input.HasError && !string.IsNullOrEmpty(input.Error) && !editor.IsValid
                    && editor.HasChanges && editor.Current == null, $"Ungültige Eingabe bei {input.Label}: {invalid}");
                _ = editor.BossPreview;
                _ = editor.HealingPreview;
                _ = editor.XpPreview;
            }
            foreach (int boundary in new[] { input.Minimum, input.Maximum })
            {
                input.Value = boundary.ToString();
                Check(editor.IsValid && editor.Current != null, $"Gültige Grenze bei {input.Label}");
                editor.Current!.Validate();
                Check(input.Read(editor.Current) == boundary, $"Feldzuordnung bei {input.Label}");
                _ = editor.BossPreview;
                _ = editor.HealingPreview;
                _ = editor.XpPreview;
            }
            input.Value = original;
        }
        Check(!editor.HasChanges, "Ungültige Eingaben vollständig korrigiert");

        var saved = new Rules(10, 4, 80, 8, 10, 12, 200, 6, 90);
        editor.Load(saved);
        Check(!editor.HasChanges && editor.Current == saved, "Serverstand vollständig geladen");
        editor.ResetDefaults();
        Check(editor.HasChanges && editor.Current == new Rules(), "Standardwerte müssen gespeichert werden");
        editor.Load(saved);
        Check(!editor.HasChanges && editor.Current == saved, "Neuladen stellt Serverstand wieder her");
        reference.Value = "010";
        Check(!editor.HasChanges, "Identische Zahlenformate erzeugen keine Änderung");
        reference.Value = "11";
        editor.Load(editor.Current!);
        Check(!editor.HasChanges && editor.Current?.ReferencePlayers == 11, "Speichern setzt Änderungsstand zurück");

        foreach (var input in editor.Fields) input.Value = input.Maximum.ToString();
        editor.Current!.Validate();
        _ = editor.XpPreview;
        foreach (var input in editor.Fields) input.Value = input.Minimum.ToString();
        editor.Current!.Validate();
        Check(editor.XpPreview.Contains("Erstes Level: 1 XP"), "XP-Vorschau mit einem Level");
    }

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception("Administration: " + name);
    }
}
