using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using DinoTame.Core;

namespace DinoTame.Admin;

public partial class CreatePlayerWindow : Window
{
    private readonly PlayerApiClient api;
    private readonly PlayerEditor names = new();
    private readonly PlayerInput id = new("Twitch-ID", "Positive Zahl ohne führende Nullen.", value =>
    {
        try { Player.ValidateId(value); return ""; }
        catch (ArgumentException) { return "1–32 Ziffern ohne führende Null eingeben."; }
    });
    private bool saving;
    public PlayerSnapshot? Created { get; private set; }

    public CreatePlayerWindow(PlayerApiClient api)
    {
        InitializeComponent();
        this.api = api;
        var inputs = new[] { id, names.Login, names.DisplayName };
        Fields.ItemsSource = inputs;
        foreach (var input in inputs)
            input.PropertyChanged += (_, _) => Refresh();
        Refresh();

        void Refresh()
        {
            Submit.IsEnabled = api.IsConfigured && inputs.All(field => !field.HasError);
            Status.Text = api.IsConfigured ? "" : "Bitte im Hauptfenster unter „Einstellungen“ die Serververbindung prüfen.";
        }
    }

    private async void Create(object sender, RoutedEventArgs e)
    {
        if (saving || !Submit.IsEnabled) return;
        saving = true;
        IsEnabled = false;
        try
        {
            Created = await api.CreateAsync(new(id.Value, names.Login.Value, names.DisplayName.Value), CancellationToken.None);
        }
        catch (PlayerApiException ex)
        {
            Status.Text = ex.StatusCode == HttpStatusCode.Conflict
                ? "Diese ID existiert bereits. Du kannst den vorhandenen Spieler über die Suche öffnen." : ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            Status.Text = "Anlegen konnte nicht bestätigt werden. Bitte prüfe die ID über die Spielersuche.";
        }
        finally { saving = false; IsEnabled = true; }
        if (Created != null) DialogResult = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (saving) e.Cancel = true;
        base.OnClosing(e);
    }
}
