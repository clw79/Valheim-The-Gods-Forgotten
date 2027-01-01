using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace TheGodsForgotten
{
    // The mod's entry point. BepInEx creates this once when the game starts.
    // It finds every class marked [Feature] (see Core/Feature.cs), starts each one in order, and
    // keeps going if one of them fails. Adding a feature never needs a change here.
    // Other mods that add inventory slots. Naming them here makes BepInEx start them before us, so ExtraSlots can see
    // that they are there and stay off. None of them is needed.
    [BepInDependency("RealmsReforged", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("shudnal.ExtraSlots", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("Azumatt.AzuExtendedPlayerInventory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("randyknapp.mods.equipmentandquickslots", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin(ModGuid, ModName, ModVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string ModGuid = "clw79.TheGodsForgotten";
        public const string ModName = "The Gods Forgotten";
        public const string ModVersion = "0.46.0";   // keep in step with package/manifest.json

        internal static ManualLogSource Log;
        internal static Harmony Harmony;

        private void Awake()
        {
            Log = Logger;
            Harmony = new Harmony(ModGuid);

            // Save the config file once at the end instead of after every setting (much faster start).
            Config.SaveOnConfigSet = false;

            foreach (Type type in FeatureTypes())
            {
                MethodInfo init = type.GetMethod("Init", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(ConfigFile) }, null);
                if (init == null)
                {
                    Log.LogError("Feature " + type.Name + " has no Init(ConfigFile), skipped.");
                    continue;
                }
                LoadFeature(type.Name, () => init.Invoke(null, new object[] { Config }));
            }

            Config.Save();
            Config.SaveOnConfigSet = true;

            Log.LogInfo(ModName + " " + ModVersion + " loaded.");
            SelfCheck.Run();
        }

        // Every class marked [Feature], lowest Order first.
        private static List<Type> FeatureTypes()
        {
            Type[] all;
            try { all = typeof(Plugin).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { all = ex.Types; }
            var list = new List<Type>();
            foreach (Type t in all)
                if (t != null && Attribute.IsDefined(t, typeof(FeatureAttribute))) list.Add(t);
            list.Sort((a, b) =>
            {
                int oa = ((FeatureAttribute)Attribute.GetCustomAttribute(a, typeof(FeatureAttribute))).Order;
                int ob = ((FeatureAttribute)Attribute.GetCustomAttribute(b, typeof(FeatureAttribute))).Order;
                return oa != ob ? oa.CompareTo(ob) : string.CompareOrdinal(a.Name, b.Name);
            });
            return list;
        }

        private static void LoadFeature(string name, Action init)
        {
            try
            {
                init();
                Log.LogInfo("Feature loaded: " + name);
                SelfCheck.Loaded(name);
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
                Log.LogError("Feature failed to load: " + name + "\n" + ex);
                SelfCheck.Failed(name, ex);
            }
        }
    }
}
