using System;
using System.Collections;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Lunaris;
using UnityEngine;

namespace AscendantRealms
{
    // Use the shipped Slots engine with its existing config and character data.
    internal static class HeroicEngine
    {
        private const string ProviderType = "ErenshorDifficultyMod.MainPlugin";
        private const string Resource = "AscendantRealms.HeroicEngine.dll";
        private static readonly Harmony Guard = new Harmony("com.abewlb44.ascendantrealms.heroic-loader");
        private static readonly Assembly LunarisAssembly = typeof(LunarisPlugin).Assembly;
        private static readonly Type Loader = LunarisAssembly.GetType("Lunaris.PluginLoader");
        private static readonly Type Descriptor = LunarisAssembly.GetType("Lunaris.PluginDescriptor");
        private static Assembly assembly;
        private static GameObject host;
        private static bool started;
        internal static bool IsBundled(Type type) => type.Assembly == assembly;
        internal static string Status { get; private set; } = "Starting Heroic progression.";

        internal static void Start()
        {
            if (started || (FusionTestSession.IsTestInstall && !FusionTestSession.IsIsolatedProfile)) return;
            started = true;
            try
            {
                if (HeroicProgression.HasProvider())
                {
                    ConnectAtlasRules();
                    return;
                }
                if (Loader == null || Descriptor == null) throw new InvalidOperationException("Lunaris plugin registry is unavailable.");
                var registry = AccessTools.DeclaredField(Loader, "_plugins")?.GetValue(null) as IList;
                if (registry == null) throw new InvalidOperationException("Lunaris plugin registry is unavailable.");
                var activator = LunarisAssembly.GetType("Lunaris.LunarisLoader", throwOnError: true);
                var target = AccessTools.DeclaredMethod(activator, "LoadPluginFull", new[] { Descriptor });
                if (target == null) throw new MissingMethodException("LunarisLoader.LoadPluginFull");

                using (var stream = typeof(HeroicEngine).Assembly.GetManifestResourceStream(Resource))
                using (var bytes = new MemoryStream())
                {
                    if (stream == null) throw new InvalidOperationException("The bundled Heroic engine is missing.");
                    stream.CopyTo(bytes);
                    assembly = Assembly.Load(bytes.ToArray());
                }
                assembly.GetType(ProviderType, throwOnError: true);
                var descriptor = Activator.CreateInstance(Descriptor);
                Descriptor.GetProperty("Assembly").SetValue(descriptor, assembly);
                Descriptor.GetProperty("Id").SetValue(descriptor, "AscendantRealms.HeroicEngine");
                Descriptor.GetProperty("SetPluginName").SetValue(descriptor, "Erenshor Heroic Evolution");

                // Lunaris resolves the config and logging fields during the component constructor.
                // Leave the runtime under Atlas ownership so it has no separate enable switch.
                registry.Add(descriptor);
                bool loaded;
                try { loaded = (bool)target.Invoke(Activator.CreateInstance(activator), new[] { descriptor }); }
                finally
                {
                    registry.Remove(descriptor);
                    host = Descriptor.GetProperty("GameObject").GetValue(descriptor) as GameObject;
                }
                if (!loaded || host == null || !HeroicProgression.HasProvider())
                    throw new InvalidOperationException("The bundled Heroic engine did not initialize.");

                Guard.Patch(target, prefix: new HarmonyMethod(typeof(HeroicEngine), nameof(PreventDuplicate)));
                ConnectAtlasRules();
                Status = "";
                Debug.Log("[AscendantRealms] Bundled Heroic AA and difficulty initialized.");
            }
            catch (Exception exception)
            {
                Stop();
                Status = "Heroic progression could not start. See the game log for details.";
                Debug.LogWarning("[AscendantRealms] Bundled Heroic engine failed: " + exception);
            }
        }

        private static void ConnectAtlasRules()
        {
            var provider = HeroicProgression.Connect(out _)?.Provider;
            HealingCriticals.Connect(provider, Guard);
            HeroicRewards.Connect(provider, Guard);
            try { RaidScaling.Install(Guard, provider); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not fit raids to one player. " + exception); }
            try { OpenWorldHealth.Install(Guard, provider); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Could not raise the health of the open world. " + exception); }
            HeroicCombatCaps.Connect(provider, Guard);
            HeroicSlots.Connect(provider, Guard);
            CoopTrial.Connect(provider, Guard);
        }

        private static bool PreventDuplicate(object __0, ref bool __result)
        {
            var candidate = __0 == null ? null : Descriptor.GetProperty("Assembly").GetValue(__0) as Assembly;
            if (host == null || candidate == null
                || !candidate.GetName().Name.StartsWith("ErenshorHeroicdifficulty", StringComparison.OrdinalIgnoreCase))
                return true;
            __result = false;
            Debug.LogWarning("[AscendantRealms] Heroic progression is already running inside Grand Atlas.");
            return false;
        }

        internal static void Stop()
        {
            Guard.UnpatchSelf();
            HealingCriticals.Disconnect();
            HeroicRewards.Disconnect();
            HeroicCombatCaps.Disconnect();
            HeroicSlots.Disconnect();
            CoopTrial.Reset();
            if (host != null)
            {
                UnityEngine.Object.Destroy(host);
                host = null;
            }
            if (assembly != null)
            {
                var lunaris = typeof(LunarisPlugin).Assembly;
                AccessTools.DeclaredMethod(lunaris.GetType("Lunaris.PluginInitializer"), "CleanupPlugin")
                    ?.Invoke(null, new object[] { assembly });
                assembly = null;
            }
            started = false;
        }
    }
}
