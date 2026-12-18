using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpDash.Core.Localization;
using IpDash.Core.Update;

namespace IpDash.App.ViewModels;

/// <summary>"Buscar actualizaciones": finds the newest release, downloads and verifies it, swaps the exe and restarts.</summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private readonly string _currentVersion;
    private readonly LogViewModel _log;

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(CheckCommand))] private bool _isBusy;
    [ObservableProperty] private string _statusText = "";

    /// <summary>Raised with the path of the new exe once it is in place; the window closes and starts it.</summary>
    public event Action<string>? RestartRequested;

    public UpdateViewModel(string currentVersion, LogViewModel log)
    {
        _currentVersion = currentVersion;
        _log = log;
        // Leftover from the previous update (it could not be deleted while it was running).
        if (Environment.ProcessPath is { } exe)
            try { File.Delete(exe + ".old"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

#pragma warning disable IL3000 // Empty Location means the single-file exe, the only copy that updates itself.
    private static bool IsPortableExe => string.IsNullOrEmpty(typeof(UpdateViewModel).Assembly.Location);
#pragma warning restore IL3000

    private bool CanCheck() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        if (!IsPortableExe || Environment.ProcessPath is not { } exe)
        {
            await Views.Dialogs.InfoAsync(L.T("Actualizaciones"), L.T("Esta copia de IpDash se actualiza desde Microsoft Store."));
            return;
        }

        IsBusy = true;
        try
        {
            StatusText = L.T("Buscando…");
            using var http = Updater.CreateClient();
            var latest = await Updater.GetLatestAsync(http);
            if (latest is null || Updater.CompareVersions(latest.Version, _currentVersion) <= 0)
            {
                StatusText = L.T("Ya tenés la última versión");
                return;
            }
            StatusText = "";
            var go = await Views.Dialogs.ConfirmAsync(L.T("Hay una versión nueva"),
                L.T("IpDash {0} está disponible (tenés la {1}).\n\nSe descarga de GitHub, se verifica que sea el archivo publicado por este proyecto y IpDash se reinicia. Si el servidor DHCP está andando, se detiene.", latest.Version, _currentVersion),
                L.T("Actualizar"));
            if (!go) return;

            var temp = exe + ".new";
            var progress = new Progress<double>(p => StatusText = L.T("Descargando… {0:P0}", p));
            var hash = await Updater.DownloadVerifiedAsync(http, latest, temp, progress);
            StatusText = L.T("Instalando…");

            // Check again right before replacing, then swap: a running exe can be renamed but not overwritten.
            if (!string.Equals(Updater.HashFile(temp), hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("El archivo cambió después de verificarlo. No se instaló nada."));
            var old = exe + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(temp, exe); }
            catch { File.Move(old, exe); throw; }

            _log.Add(L.T("Actualizado a {0} (SHA-256 {1}).", latest.Version, hash));
            RestartRequested?.Invoke(exe);
        }
        catch (Exception ex)
        {
            StatusText = "";
            _log.Add(L.T("No se pudo actualizar: {0}", ex.Message));
            await Views.Dialogs.InfoAsync(L.T("Actualizaciones"), L.T("No se pudo actualizar: {0}", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }
}
