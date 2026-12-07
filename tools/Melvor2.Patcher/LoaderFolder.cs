// Prepares the folder the game engine starts the mod loader from, without changing any game file.
//
// Usage: Melvor2.Patcher link <game data folder> <loader data folder>
//
// The engine starts a .NET assembly from "data_<assembly name>_windows_x86_64" and expects the .NET runtime
// beside it. This copies the runtime files (Microsoft's own, already in the game's data folder) into the
// loader's folder and writes the two small .json files .NET needs to start there. The game's own DLLs stay
// where they are; the loader finds them at run time.

using System.Text.Json;
using System.Text.Json.Nodes;

internal static class LoaderFolder
{
    private const string GameName = "GamesByMalcs.Melvor2";
    private const string LoaderName = "Melvor2.ModLoader";

    public static int Create(string gameData, string loaderData)
    {
        try
        {
            string depsPath = Path.Combine(gameData, GameName + ".deps.json");
            JsonObject deps = JsonNode.Parse(File.ReadAllText(depsPath))!.AsObject();
            string targetName = deps["runtimeTarget"]!["name"]!.GetValue<string>();
            JsonObject target = deps["targets"]![targetName]!.AsObject();

            string? packKey = target.Select(p => p.Key).FirstOrDefault(k => k.StartsWith("runtimepack.", StringComparison.Ordinal));
            if (packKey == null) throw new InvalidOperationException("The game no longer ships its own .NET runtime. The game may have changed.");
            JsonObject pack = target[packKey]!.AsObject();

            Directory.CreateDirectory(loaderData);
            int copied = 0;
            foreach (string group in new[] { "runtime", "native" })
            {
                if (pack[group] is not JsonObject files) continue;
                foreach (string file in files.Select(f => f.Key))
                {
                    string from = Path.Combine(gameData, file);
                    if (!File.Exists(from)) continue;
                    File.Copy(from, Path.Combine(loaderData, file), overwrite: true);
                    copied++;
                }
            }
            if (!File.Exists(Path.Combine(loaderData, "hostfxr.dll")) || !File.Exists(Path.Combine(loaderData, "coreclr.dll")))
            {
                throw new InvalidOperationException("The .NET runtime was not found in the game's data folder.");
            }

            // Same manifest as the game's, with the game and its libraries replaced by the loader alone.
            string packVersion = packKey[(packKey.LastIndexOf('/') + 1)..];
            string packName = packKey[..packKey.LastIndexOf('/')];
            string loaderKey = LoaderName + "/1.0.0";
            var newTarget = new JsonObject
            {
                [loaderKey] = new JsonObject
                {
                    ["dependencies"] = new JsonObject { [packName] = packVersion },
                    ["runtime"] = new JsonObject { [LoaderName + ".dll"] = new JsonObject() },
                },
                [packKey] = pack.DeepClone(),
            };
            var newDeps = new JsonObject
            {
                ["runtimeTarget"] = deps["runtimeTarget"]!.DeepClone(),
                ["compilationOptions"] = new JsonObject(),
                ["targets"] = new JsonObject { [targetName] = newTarget },
                ["libraries"] = new JsonObject
                {
                    [loaderKey] = new JsonObject { ["type"] = "project", ["serviceable"] = false, ["sha512"] = "" },
                    [packKey] = deps["libraries"]![packKey]!.DeepClone(),
                },
            };
            File.WriteAllText(Path.Combine(loaderData, LoaderName + ".deps.json"),
                newDeps.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Copy(Path.Combine(gameData, GameName + ".runtimeconfig.json"),
                Path.Combine(loaderData, LoaderName + ".runtimeconfig.json"), overwrite: true);

            Console.WriteLine($"Loader folder ready: {loaderData} ({copied} runtime files)");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Could not prepare the loader folder: " + e.Message);
            return 1;
        }
    }
}
