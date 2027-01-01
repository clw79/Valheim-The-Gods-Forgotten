using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TheGodsForgotten
{
    // Easy planting, part 2: the grid.
    //
    // How it works:
    //  - While you hold a plant on the cultivator, the game shows one see-through copy of it (the placement ghost) and
    //    moves it every frame in Player.UpdatePlacementGhost. After that we line it up with crops nearby and lay out
    //    more copies next to it, in rows away from you and columns to your right.
    //  - Each spot gets the checks the game does for a growing plant. Spots where it wouldn't grow turn red and are skipped.
    //  - You click, and the game plants the first one in Player.TryPlacePiece. Right after that we plant the rest and take
    //    a seed for each.
    internal static partial class EasyPlanting
    {
        private struct Spot
        {
            internal Vector3 Pos;
            internal bool Ok;
        }

        private static readonly AccessTools.FieldRef<Player, GameObject> GhostRef =
            AccessTools.FieldRefAccess<Player, GameObject>("m_placementGhost");
        private static readonly AccessTools.FieldRef<Player, Player.PlacementStatus> StatusRef =
            AccessTools.FieldRefAccess<Player, Player.PlacementStatus>("m_placementStatus");
        private static readonly MethodInfo GetRightItem = AccessTools.Method(typeof(Humanoid), "GetRightItem");
        private static readonly MethodInfo GetPlaceDurability = AccessTools.Method(typeof(Player), "GetPlaceDurability");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int GlowId = Shader.PropertyToID("_EmissionColor");

        private const float RecheckSeconds = 0.25f;

        private static readonly List<GameObject> Ghosts = new List<GameObject>();
        private static readonly List<Spot> Spots = new List<Spot>();
        private static readonly Dictionary<string, float> SpacingFor = new Dictionary<string, float>();
        private static GameObject _ghostHolder;
        private static GameObject _ghostSource;
        private static bool _planting;                       // a plant is selected and its ghost is showing
        private static Vector3 _origin, _away;
        private static int _rows, _columns;
        private static float _spacing, _nextCheck;
        private static Player.PlacementStatus _firstStatus;  // the spot under the game's own ghost

        private static void ClearGrid()
        {
            foreach (GameObject g in Ghosts) if (g != null) UnityEngine.Object.Destroy(g);
            Ghosts.Clear();
            Spots.Clear();
            _ghostSource = null;
            _planting = false;
        }

        // ---------------------------------------------------------------- keys

        private static bool Pressed(ConfigEntry<KeyboardShortcut> k)
        {
            return k.Value.MainKey != KeyCode.None && k.Value.IsDown();
        }

        private static void CheckKeys(Player player)
        {
            int rows = Rows.Value, columns = Columns.Value;
            if (Pressed(RowsUpKey)) rows++;
            if (Pressed(RowsDownKey)) rows--;
            if (Pressed(ColumnsUpKey)) columns++;
            if (Pressed(ColumnsDownKey)) columns--;
            rows = Mathf.Clamp(rows, 1, MaxGrid.Value);
            columns = Mathf.Clamp(columns, 1, MaxGrid.Value);
            if (rows == Rows.Value && columns == Columns.Value) return;
            Rows.Value = rows;
            Columns.Value = columns;
            player.Message(MessageHud.MessageType.TopLeft,
                "Planting grid: " + rows + " x " + columns + " (" + rows * columns + ")");
        }

        // ---------------------------------------------------------------- layout

        // Metres between two plants, so that neither stops the other from growing. The game looks for anything within
        // m_growRadius, and a neighbour that has already grown can be wider than its sprout.
        private static float Spacing(Plant plant)
        {
            float space;
            if (!SpacingFor.TryGetValue(plant.name, out space))
            {
                float widest = 0f;
                foreach (GameObject grown in plant.m_grownPrefabs)
                    if (grown != null) widest = Mathf.Max(widest, Reach(grown) * Mathf.Max(1f, plant.m_maxScale));
                float twoRadii = Mathf.Max(0.5f, plant.m_growRadius * 2f);
                space = Mathf.Clamp(plant.m_growRadius + widest + 0.1f, twoRadii, Mathf.Min(twoRadii * 2f, twoRadii + 2f));
                SpacingFor[plant.name] = space;
            }
            return space + ExtraSpacing.Value;
        }

        // How far a prefab's solid shapes reach sideways from its middle. Prefabs have no live bounds, so work it out.
        private static float Reach(GameObject prefab)
        {
            float reach = 0f;
            foreach (Collider c in prefab.GetComponentsInChildren<Collider>(true))
            {
                if (!c.enabled || (SpaceMask() & (1 << c.gameObject.layer)) == 0) continue;   // the game doesn't look at it
                Vector3 middle, half;
                var box = c as BoxCollider;
                var ball = c as SphereCollider;
                var capsule = c as CapsuleCollider;
                var mesh = c as MeshCollider;
                if (box != null) { middle = box.center; half = box.size * 0.5f; }
                else if (ball != null) { middle = ball.center; half = Vector3.one * ball.radius; }
                else if (capsule != null)
                {
                    middle = capsule.center;
                    half = Vector3.one * capsule.radius;
                    half[capsule.direction] = Mathf.Max(capsule.radius, capsule.height * 0.5f);
                }
                else if (mesh != null && mesh.sharedMesh != null)
                {
                    middle = mesh.sharedMesh.bounds.center;
                    half = mesh.sharedMesh.bounds.extents;
                }
                else continue;

                Transform root = prefab.transform;
                Vector3 m = c.transform.TransformPoint(middle) - root.position;
                Vector3 x = c.transform.TransformVector(new Vector3(half.x, 0f, 0f));
                Vector3 y = c.transform.TransformVector(new Vector3(0f, half.y, 0f));
                Vector3 z = c.transform.TransformVector(new Vector3(0f, 0f, half.z));
                float sideX = Mathf.Abs(m.x) + Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x);
                float sideZ = Mathf.Abs(m.z) + Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z);
                reach = Mathf.Max(reach, Mathf.Max(sideX, sideZ));
            }
            return reach;
        }

        private static void UpdateGrid(Player player, bool clicking)
        {
            GameObject ghost = GhostRef(player);
            Piece piece = player.GetSelectedPiece();
            Plant plant = piece != null ? piece.GetComponent<Plant>() : null;
            // Vines climb a wall, so a grid on the ground makes no sense for them.
            if (ghost == null || !ghost.activeSelf || plant == null || plant.m_attachDistance > 0f || ZoneSystem.instance == null)
            {
                if (_planting || Ghosts.Count > 0) ClearGrid();
                return;
            }
            _planting = true;

            float spacing = Spacing(plant);
            if (Snap.Value && !AltHeld()) SnapGhost(ghost, piece, plant, spacing);

            int rows = Mathf.Min(Rows.Value, MaxGrid.Value), columns = Mathf.Min(Columns.Value, MaxGrid.Value);
            int extra = rows * columns - 1;
            if (_ghostSource != ghost || Ghosts.Count != extra)
            {
                ClearGrid();
                _planting = true;
                _ghostSource = ghost;
                for (int i = 0; i < extra; i++) Ghosts.Add(CopyGhost(ghost));
                _nextCheck = 0f;
            }
            if (extra == 0) return;

            // Rows go along the compass direction nearest to where you look, so fields line up between visits.
            Vector3 look = player.GetLookDir();
            Vector3 away = Mathf.Abs(look.x) > Mathf.Abs(look.z)
                ? new Vector3(Mathf.Sign(look.x), 0f, 0f)
                : new Vector3(0f, 0f, Mathf.Sign(look.z));
            Vector3 origin = ghost.transform.position;

            // Looking at every spot is the heavy part, so only do it when something moved, now and then, and on a click.
            if (clicking || Time.time >= _nextCheck || (origin - _origin).sqrMagnitude > 0.0001f || away != _away ||
                rows != _rows || columns != _columns || spacing != _spacing)
            {
                _nextCheck = Time.time + RecheckSeconds;
                _origin = origin;
                _away = away;
                _rows = rows;
                _columns = columns;
                _spacing = spacing;
                LayOut(piece, plant, ghost.transform.rotation);
            }

            // The game lets you plant on top of another crop. In a grid that is only a wasted seed, so don't.
            if (_firstStatus != Player.PlacementStatus.Valid && StatusRef(player) == Player.PlacementStatus.Valid)
            {
                StatusRef(player) = _firstStatus;
                ghost.GetComponent<Piece>().SetInvalidPlacementHeightlight(true);
            }
        }

        private static void LayOut(Piece piece, Plant plant, Quaternion rotation)
        {
            Spots.Clear();
            _firstStatus = CheckSpot(_origin, piece, plant);
            Vector3 right = Vector3.Cross(Vector3.up, _away);
            for (int i = 1; i < _rows * _columns; i++)
            {
                Vector3 p = _origin + _away * (i / _columns * _spacing) + right * (i % _columns * _spacing);
                bool ok = OnGround(ref p, _origin.y) && CheckSpot(p, piece, plant) == Player.PlacementStatus.Valid;
                Spots.Add(new Spot { Pos = p, Ok = ok });

                GameObject g = Ghosts[i - 1];
                if (g == null) continue;
                g.transform.SetPositionAndRotation(p, rotation);
                if (ok)
                {
                    MaterialMan.instance.ResetValue(g, ColorId);
                    MaterialMan.instance.ResetValue(g, GlowId);
                }
                else
                {
                    MaterialMan.instance.SetValue(g, ColorId, Color.red);
                    MaterialMan.instance.SetValue(g, GlowId, Color.red * 0.7f);
                }
            }
        }

        // A copy of the ghost that is only a picture. The scripts have to go before the copy wakes up: a Plant without
        // its network part would raise an error in the game's shared update loop, and that stops every plant from growing.
        private static GameObject CopyGhost(GameObject ghost)
        {
            if (_ghostHolder == null)
            {
                _ghostHolder = new GameObject("TheGodsForgotten_PlantGhosts");
                _ghostHolder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_ghostHolder);
            }
            GameObject g = UnityEngine.Object.Instantiate(ghost, _ghostHolder.transform, false);
            g.name = "TGF_GridGhost";
            foreach (MonoBehaviour script in g.GetComponentsInChildren<MonoBehaviour>(true))
                if (script != null) UnityEngine.Object.DestroyImmediate(script);
            foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
            g.transform.SetParent(null, false);
            SceneManager.MoveGameObjectToScene(g, ghost.scene);   // so it goes away with the world when you log out
            return g;
        }

        // Puts a spot on the ground. False when the ground there is much higher or lower than at the first plant.
        private static bool OnGround(ref Vector3 p, float firstY)
        {
            float height;
            if (!ZoneSystem.instance.GetGroundHeight(p, out height) || Mathf.Abs(height - firstY) > 3f) return false;
            p.y = height;
            return true;
        }

        // Moves the ghost onto the grid of the nearest crop, when that spot is free.
        private static void SnapGhost(GameObject ghost, Piece piece, Plant plant, float spacing)
        {
            Vector3 pos = ghost.transform.position;
            Transform nearest = null;
            float best = float.MaxValue;
            int count = Physics.OverlapSphereNonAlloc(pos, spacing * 1.6f, Nearby, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                Transform crop = CropOf(Nearby[i]);
                if (crop == null) continue;
                float d = (crop.position - pos).sqrMagnitude;
                if (d < best) { best = d; nearest = crop; }
            }
            if (nearest == null) return;
            Vector3 a = nearest.position;
            var p = new Vector3(a.x + Mathf.Round((pos.x - a.x) / spacing) * spacing, pos.y,
                                a.z + Mathf.Round((pos.z - a.z) / spacing) * spacing);
            if (OnGround(ref p, pos.y) && CheckSpot(p, piece, plant) == Player.PlacementStatus.Valid)
                ghost.transform.position = p;
        }

        // The planted sprout or grown crop this collider belongs to, or null.
        private static Transform CropOf(Collider c)
        {
            Plant plant = c.GetComponentInParent<Plant>();
            if (plant != null) return plant.GetComponent<ZNetView>() != null ? plant.transform : null;   // no ZNetView = a ghost
            Pickable crop = c.GetComponentInParent<Pickable>();
            return crop != null && Seeds().ContainsKey(Utils.GetPrefabName(crop.gameObject)) ? crop.transform : null;
        }

        // ---------------------------------------------------------------- planting

        private static void PlantRest(Player player, Piece piece)
        {
            bool free = IsFree(player, piece);
            var tool = GetRightItem.Invoke(player, null) as ItemDrop.ItemData;
            Skills.SkillType skill = player.GetBuildTool() != null ? player.GetBuildTool().m_skill : Skills.SkillType.None;
            Quaternion rotation = GhostRef(player).transform.rotation;
            int planted = 1, wanted = 1;
            string problem = null;
            foreach (Spot s in Spots)
            {
                if (!s.Ok) continue;
                wanted++;
                if (problem != null) continue;
                // The game takes the seed for the first plant only after this, so keep one back for it.
                if (!free && !HaveFor(player, piece, 2)) { problem = "not enough seeds for the rest"; continue; }
                if (UseDurability.Value && tool != null && tool.m_shared.m_useDurability)
                {
                    if (tool.m_durability <= 0f) { problem = "your cultivator is worn out"; continue; }
                    float wear = (float)GetPlaceDurability.Invoke(player, new object[] { tool });
                    tool.m_durability -= wear * Game.m_durabilityRate;
                }
                PlantOne(player, piece, s.Pos, rotation, free);
                if (skill != Skills.SkillType.None) player.RaiseSkill(skill);
                planted++;
            }
            if (problem != null)
                player.Message(MessageHud.MessageType.TopLeft, "Planted " + planted + " of " + wanted + ": " + problem);
        }

        [HarmonyPatch]
        private static class GridPatches
        {
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "Update")]
            private static void Keys(Player __instance)
            {
                if (!_planting || __instance != Player.m_localPlayer) return;
                if (!__instance.InPlaceMode()) { ClearGrid(); return; }
                if (Enabled.Value && Util.CanUseHotkeys() && !Hud.IsPieceSelectionVisible()) CheckKeys(__instance);
            }

            // flashGuardStone is only true when the game calls this for a click.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "UpdatePlacementGhost")]
            private static void Ghost(Player __instance, bool flashGuardStone)
            {
                if (__instance != Player.m_localPlayer) return;
                if (!Enabled.Value) { if (_planting) ClearGrid(); return; }
                try { UpdateGrid(__instance, flashGuardStone); }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("EasyPlanting: the grid could not be shown: " + ex);
                    ClearGrid();
                }
            }

            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "TryPlacePiece")]
            private static void Planted(Player __instance, Piece piece, bool __result)
            {
                if (!__result || !Enabled.Value || !_planting || Spots.Count == 0) return;
                if (__instance != Player.m_localPlayer || piece == null || piece.GetComponent<Plant>() == null) return;
                try { PlantRest(__instance, piece); }
                catch (Exception ex) { Plugin.Log.LogWarning("EasyPlanting: planting the grid failed: " + ex); }
                _nextCheck = 0f;
            }

            // Another tool, or the tool put away.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Player), "SetPlaceMode")]
            private static void ToolChanged(Player __instance)
            {
                if (__instance == Player.m_localPlayer) ClearGrid();
            }
        }
    }
}
