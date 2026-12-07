using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Godot;

namespace GodotPlugins.Game
{
    /// <summary>
    /// The entry point the game engine looks for in the project's main assembly. The installer points the
    /// engine at this assembly (Godot's override.cfg, "project/assembly_name"), so the engine starts here
    /// and the game's own DLL is loaded untouched, with its publisher's signature intact.
    /// The type and method names are fixed by the engine.
    /// </summary>
    internal static class Main
    {
        [UnmanagedCallersOnly]
        private static byte InitializeFromGameProject(nint godotDllHandle, nint outManagedCallbacks, nint unmanagedCallbacks, int unmanagedCallbacksSize)
        {
            try
            {
                return Melvor2.ModLoader.DirectStart.Run(godotDllHandle, outManagedCallbacks, unmanagedCallbacks, unmanagedCallbacksSize);
            }
            catch (Exception e)
            {
                Melvor2.ModLoader.DirectStart.Note("Could not start the game: " + e);
                return 0;
            }
        }
    }
}

namespace Melvor2.ModLoader
{
    /// <summary>
    /// Starts the real game from the loader, then the mods. Nothing here names a Godot or game type until the
    /// game's folder has been added to the places assemblies are looked for, because this assembly lives in
    /// its own folder with only the .NET runtime beside it.
    /// </summary>
    internal static class DirectStart
    {
        private const string GameAssembly = "GamesByMalcs.Melvor2";
        private static readonly List<string> s_probe = new();
        private static string s_root = "";

        public static unsafe byte Run(nint godotDllHandle, nint outManagedCallbacks, nint unmanagedCallbacks, int unmanagedCallbacksSize)
        {
            Assembly self = typeof(DirectStart).Assembly;
            string loaderDir = Path.GetDirectoryName(Path.GetFullPath(self.Location))!;
            s_root = Path.GetDirectoryName(loaderDir)!;
            string gameDir = Path.Combine(s_root, "data_" + GameAssembly + "_windows_x86_64");
            string gameDll = Path.Combine(gameDir, GameAssembly + ".dll");
            if (!File.Exists(gameDll)) throw new FileNotFoundException("The game's own DLL was not found.", gameDll);

            AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(self) ?? AssemblyLoadContext.Default;
            s_probe.Add(gameDir);
            context.Resolving += Resolve;

            // Hand the engine's call to the game's own entry point, unchanged, so the game sets itself up
            // exactly as it does without the mod.
            Assembly game = context.LoadFromAssemblyPath(gameDll);
            Type main = game.GetType("GodotPlugins.Game.Main", throwOnError: true)!;
            MethodInfo init = main.GetMethod("InitializeFromGameProject", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                ?? throw new MissingMethodException("The game's entry point was not found. The game may have changed.");
            var entry = (delegate* unmanaged<nint, nint, nint, int, byte>)init.MethodHandle.GetFunctionPointer();
            byte ok = entry(godotDllHandle, outManagedCallbacks, unmanagedCallbacks, unmanagedCallbacksSize);
            if (ok == 0)
            {
                Note("The game's own start-up reported a failure.");
                return 0;
            }

            try
            {
                ScheduleMods();
            }
            catch (Exception e)
            {
                // The game itself is fine: let it run without mods.
                Note("Mods were not started: " + e);
            }
            return 1;
        }

        /// <summary>The scene tree does not exist yet, so the mods start on the engine's first idle moment.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ScheduleMods() => Callable.From(Bootstrap.Start).CallDeferred();

        private static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
        {
            foreach (string dir in s_probe)
            {
                string path = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
            }
            return null;
        }

        /// <summary>The engine's own log is not available this early, so problems go to a file in the game folder.</summary>
        public static void Note(string message)
        {
            try
            {
                if (s_root.Length == 0) s_root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(typeof(DirectStart).Assembly.Location))!)!;
                File.AppendAllText(Path.Combine(s_root, "Melvor2.ModLoader.log"), "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message + System.Environment.NewLine);
            }
            catch (Exception)
            {
            }
        }
    }
}
