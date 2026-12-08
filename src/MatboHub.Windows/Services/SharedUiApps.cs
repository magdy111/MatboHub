using System;
using System.IO;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace MatboHub.Services;

/// <summary>
/// The app actions the shared pages send. The Mac already answers all of these under these names
/// (mac/Sources/MatboHub/Engine.swift), so a button in the page works on both shells without a
/// translation layer. Each one calls the service the XAML page called, so Open means the same
/// thing wherever it is pressed and Remove is the same removal Settings &gt; Apps runs.
/// </summary>
public static partial class SharedUi
{
    private static async Task<JsonNode?> AppAsync(string method, JsonObject p)
    {
        var id = p["id"]?.GetValue<string>() ?? "";

        switch (method)
        {
            case "app:open":
            {
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("No app was named.");
                if (!InstallService.OpenInstalled(id, out var error))
                    throw new InvalidOperationException(string.IsNullOrEmpty(error)
                        ? "There is nothing installed to open yet."
                        : error);
                return new JsonObject { ["ok"] = true };
            }

            case "app:reveal":
            {
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("No app was named.");
                var folder = InstallService.AppRoot(id);
                if (!Directory.Exists(folder))
                    throw new InvalidOperationException("That app has no folder on this machine.");

                Log.Info($"App: opening the folder for {id} ({folder})");
                Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
                return new JsonObject { ["ok"] = true };
            }

            case "app:rollback":
            {
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("No app was named.");
                var result = await Task.Run(() => InstallService.Rollback(id));
                Log.Info($"App: rollback of {id} {(result.Ok ? "done" : "refused")} ({result.Message})");
                return new JsonObject
                {
                    ["ok"] = result.Ok,
                    ["message"] = result.Message,
                    ["code"] = result.Code
                };
            }

            case "app:uninstall":
            {
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("No app was named.");
                var removeData = p["removeData"]?.GetValue<bool>() ?? false;
                var result = await Task.Run(() => UninstallService.RemoveApp(id, removeData));
                Log.Info($"App: removal of {id} {(result.Ok ? "done" : "refused")} ({result.Message})");
                return new JsonObject
                {
                    ["ok"] = result.Ok,
                    ["message"] = result.Message,
                    ["code"] = result.Code
                };
            }

            case "app:uninstall-info":
                // What removing this app would take with it. Windows keeps no per-app backups the
                // way the Mac does, so the list is empty and the page says nothing about them.
                // canRemoveData is the page asking whether it may offer the data folder as a
                // choice: UninstallService.RemoveApp carries that flag out, so it may.
                return new JsonObject { ["backups"] = new JsonArray(), ["canRemoveData"] = true };
        }

        throw new InvalidOperationException($"unknown method {method}");
    }
}
