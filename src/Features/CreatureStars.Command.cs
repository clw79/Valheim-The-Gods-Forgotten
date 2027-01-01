using System;
using HarmonyLib;
using UnityEngine;

namespace TheGodsForgotten
{
    // A console command for testing, because a 5-star creature is rare. Needs devcommands, like the game's spawn.
    //   tgf_star Greydwarf 5 Frost     a 5-star Frost Greydwarf in front of you
    //   tgf_star Greydwarf 5           the same with a random power
    //   tgf_star                       the star limit and chance where you stand
    internal static partial class CreatureStars
    {
        [HarmonyPatch(typeof(Terminal), "InitTerminal")]
        private static class CommandPatch
        {
            private static bool s_added;

            private static void Postfix()
            {
                if (s_added) return;
                s_added = true;
                new Terminal.ConsoleCommand("tgf_star",
                    "[creature] [stars] [power] The Gods Forgotten: spawn a creature with stars, or show the star limit and chance here",
                    Run, isCheat: true);
            }

            private static void Run(Terminal.ConsoleEventArgs args)
            {
                Player me = Player.m_localPlayer;
                Terminal t = args.Context;
                if (me == null || ZNetScene.instance == null) return;
                if (args.Length < 2)
                {
                    t.AddString("Bosses beaten: " + BossesBeaten() + ", star limit: " + StarLimit() + ", chance per star here: " +
                        SpawnSystem.GetLevelUpChance(me.transform.position, DistanceChance(me.transform.position)).ToString("0.#") + "%");
                    return;
                }

                GameObject prefab = ZNetScene.instance.GetPrefab(args[1]);
                Character kind = prefab == null ? null : prefab.GetComponent<Character>();
                if (kind == null || kind.IsPlayer()) { t.AddString("No creature called " + args[1] + "."); return; }
                if (kind.IsBoss()) { t.AddString("Bosses never have stars."); return; }

                int stars = Mathf.Clamp(args.TryParameterInt(2, 5), 0, 10);
                Power power = Power.None;
                bool chosen = args.Length > 3 && Enum.TryParse(args[3], true, out power) && Enum.IsDefined(typeof(Power), power);

                Vector3 pos = me.transform.position + me.transform.forward * 4f + Vector3.up;
                Character c = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity).GetComponent<Character>();
                if (stars > 0) c.SetLevel(stars + 1);
                if (chosen) SetPower(c, power); else RollPower(c);
                SetUp(c);
                t.AddString("Spawned " + c.GetHoverName() + " with " + stars + " stars, " + Mathf.RoundToInt(c.GetMaxHealth()) + " health.");
            }
        }
    }
}
