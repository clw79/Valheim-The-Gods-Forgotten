using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace TheGodsForgotten
{
    // Startup self-check (copied from Realms Reforged 1.44.0).
    //
    // After a Valheim update, a game function the mod hooks into can be renamed or removed. Before,
    // that showed up as one error buried somewhere in the log, and you found out while playing that a
    // feature quietly did nothing. Now, once every feature has loaded, the mod:
    //  1. looks up every game function any feature hooks into (also for features that are switched
    //     off, so you know before turning them on) and lists the ones that are gone, and
    //  2. writes one summary to the log: which features loaded, which are off, which failed and why.
    // If a feature failed, you also get a short message on screen when you enter the world.
    internal static class SelfCheck
    {
        private enum State { Loaded, Off, Failed }

        private class Result
        {
            public string Name;
            public State State;
            public string Detail;
        }

        private static readonly List<Result> Results = new List<Result>();
        private static readonly List<string> Missing = new List<string>();
        private static bool _shown;

        internal static void Loaded(string name) { Results.Add(new Result { Name = name, State = State.Loaded }); }
        internal static void Off(string name, string why) { Results.Add(new Result { Name = name, State = State.Off, Detail = why }); }

        internal static void Failed(string name, Exception ex)
        {
            Results.Add(new Result { Name = name, State = State.Failed, Detail = FirstLine(ex) });
        }

        // Called once, at the end of Plugin.Awake.
        internal static void Run()
        {
            try { FindMissingTargets(); }
            catch (Exception ex) { Plugin.Log.LogWarning("SelfCheck: could not check game functions: " + ex.Message); }
            WriteSummary();
            if (Failures() > 0)
                Plugin.Harmony.PatchAll(typeof(SpawnPatch));
        }

        private static int Failures() { return Results.Count(r => r.State == State.Failed); }

        // ---------------------------------------------------------------- game functions

        private static void FindMissingTargets()
        {
            foreach (Type t in typeof(SelfCheck).Assembly.GetTypes())
            {
                try { CheckType(t); }
                catch (Exception ex) { Missing.Add(FeatureOf(t) + ": " + t.Name + " could not be checked (" + FirstLine(ex) + ")"); }
            }
        }

        private static void CheckType(Type t)
        {
            {
                List<HarmonyMethod> classInfo = Infos(t);
                bool hasTargetMethods = Declared(t, "TargetMethods") != null || Declared(t, "TargetMethod") != null;
                if (classInfo.Count == 0 && !hasTargetMethods) return;

                if (hasTargetMethods) { CheckTargetMethods(t); return; }

                HarmonyMethod cls = Merge(classInfo);
                bool anyMethodLevel = false;
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    List<HarmonyMethod> mInfo = Infos(m);
                    if (mInfo.Count == 0) continue;
                    anyMethodLevel = true;
                    var all = new List<HarmonyMethod> { cls };
                    all.AddRange(mInfo);
                    Check(t, Merge(all));
                }
                if (!anyMethodLevel) Check(t, cls);
            }
        }

        // A static method the class itself declares, or null. Plain reflection on purpose: Harmony's
        // AccessTools.Method writes a warning to the log for every name it can't find (1.44.0 test).
        private static MethodInfo Declared(Type t, string name)
        {
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (m.Name == name) return m;
            return null;
        }

        private static List<HarmonyMethod> Infos(MemberInfo member)
        {
            var list = new List<HarmonyMethod>();
            foreach (object a in member.GetCustomAttributes(typeof(HarmonyPatch), false))
                list.Add(((HarmonyPatch)a).info);
            return list;
        }

        private static HarmonyMethod Merge(List<HarmonyMethod> infos)
        {
            var r = new HarmonyMethod();
            foreach (HarmonyMethod i in infos)
            {
                if (i == null) continue;
                if (i.declaringType != null) r.declaringType = i.declaringType;
                if (i.methodName != null) r.methodName = i.methodName;
                if (i.argumentTypes != null) r.argumentTypes = i.argumentTypes;
                if (i.methodType != null) r.methodType = i.methodType;
            }
            return r;
        }

        private static void Check(Type patchClass, HarmonyMethod info)
        {
            if (info.declaringType == null) return;
            MethodType kind = info.methodType ?? MethodType.Normal;
            MethodBase found;
            string what;
            switch (kind)
            {
                case MethodType.Constructor:
                    found = AccessTools.Constructor(info.declaringType, info.argumentTypes);
                    what = info.declaringType.Name + " constructor";
                    break;
                case MethodType.Getter:
                    if (info.methodName == null) return;
                    found = AccessTools.PropertyGetter(info.declaringType, info.methodName);
                    what = info.declaringType.Name + "." + info.methodName + " (get)";
                    break;
                case MethodType.Setter:
                    if (info.methodName == null) return;
                    found = AccessTools.PropertySetter(info.declaringType, info.methodName);
                    what = info.declaringType.Name + "." + info.methodName + " (set)";
                    break;
                case MethodType.Normal:
                    if (info.methodName == null) return;
                    found = AccessTools.Method(info.declaringType, info.methodName, info.argumentTypes);
                    what = info.declaringType.Name + "." + info.methodName;
                    break;
                default:
                    return;
            }
            if (found == null) Missing.Add(FeatureOf(patchClass) + ": " + what);
        }

        private static void CheckTargetMethods(Type patchClass)
        {
            MethodInfo many = Declared(patchClass, "TargetMethods");
            MethodInfo one = Declared(patchClass, "TargetMethod");
            try
            {
                if (many != null && many.IsStatic)
                {
                    var targets = many.Invoke(null, many.GetParameters().Length == 0 ? null : new object[many.GetParameters().Length]) as IEnumerable;
                    if (targets == null) return;
                    int i = 0;
                    foreach (object m in targets)
                    {
                        if (m == null) Missing.Add(FeatureOf(patchClass) + ": " + patchClass.Name + " target #" + (i + 1));
                        i++;
                    }
                }
                else if (one != null && one.IsStatic && one.GetParameters().Length == 0)
                {
                    if (one.Invoke(null, null) == null) Missing.Add(FeatureOf(patchClass) + ": " + patchClass.Name + " target");
                }
            }
            catch (Exception ex)
            {
                Missing.Add(FeatureOf(patchClass) + ": " + patchClass.Name + " (" + FirstLine(ex) + ")");
            }
        }

        // The feature a patch class belongs to: its outermost class (the feature class).
        private static string FeatureOf(Type t)
        {
            while (t.DeclaringType != null) t = t.DeclaringType;
            return t.Name;
        }

        // ---------------------------------------------------------------- summary

        private static void WriteSummary()
        {
            var loaded = Results.Where(r => r.State == State.Loaded).Select(r => r.Name).ToList();
            var off = Results.Where(r => r.State == State.Off).ToList();
            var failed = Results.Where(r => r.State == State.Failed).ToList();

            var sb = new StringBuilder();
            sb.AppendLine("==== " + Plugin.ModName + " " + Plugin.ModVersion + " self-check ====");
            sb.AppendLine("Started (" + loaded.Count + ", each may still be switched off in its own section): " + string.Join(", ", loaded.ToArray()));
            if (off.Count > 0)
                sb.AppendLine("Off (" + off.Count + "): " + string.Join(", ", off.Select(r => r.Name + " [" + r.Detail + "]").ToArray()));
            if (failed.Count > 0)
            {
                sb.AppendLine("FAILED (" + failed.Count + "):");
                foreach (Result r in failed) sb.AppendLine("  " + r.Name + ": " + r.Detail);
            }
            if (Missing.Count > 0)
            {
                sb.AppendLine("Game functions not found (" + Missing.Count + "), probably renamed by a Valheim update:");
                foreach (string m in Missing.Distinct()) sb.AppendLine("  " + m);
            }
            else
            {
                sb.AppendLine("All game functions the mod hooks into were found.");
            }
            sb.Append("====");

            if (failed.Count > 0 || Missing.Count > 0) Plugin.Log.LogWarning(sb.ToString());
            else Plugin.Log.LogInfo(sb.ToString());
        }

        private static string FirstLine(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            string s = ex.GetType().Name + ": " + ex.Message;
            int nl = s.IndexOf('\n');
            return nl >= 0 ? s.Substring(0, nl).TrimEnd() : s;
        }

        // ---------------------------------------------------------------- in game

        [HarmonyPatch(typeof(Player), "OnSpawned")]
        private static class SpawnPatch
        {
            private static void Postfix(Player __instance)
            {
                if (_shown || __instance != Player.m_localPlayer) return;
                _shown = true;
                int n = Failures();
                if (n == 0) return;
                string names = string.Join(", ", Results.Where(r => r.State == State.Failed).Select(r => r.Name).ToArray());
                __instance.Message(MessageHud.MessageType.Center,
                    Plugin.ModName + ": " + n + (n == 1 ? " feature" : " features") + " failed to load (" + names + "). See the BepInEx log.");
            }
        }
    }
}
