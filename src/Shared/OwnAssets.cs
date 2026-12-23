using System;
using System.Collections.Generic;
using System.Reflection;
using SoftReferenceableAssets;
using UnityEngine;

namespace TheGodsForgotten
{
    // Lets the game "load" things this mod makes in memory, such as our own places in the world.
    //
    // The game doesn't keep its locations in memory. It keeps an ID for each one (a SoftReference) and asks one
    // loader, SoftReferenceableAssets.AssetBundleLoader, to fetch the real object from the game files when somebody
    // comes near. That loader has a list with one entry per object: its ID, where it is in the game files, the object
    // itself once loaded, and how many users it has. It unloads an object when nobody uses it any more.
    //
    // We add an entry of our own that is already loaded and always has one user (us). So the game finds our object
    // right away, never looks for it in the game files and never unloads it.
    //
    // The loader itself has to stay in place: Jotunn and More World Locations stop working if it is swapped for
    // another one. The list is private to the game, which is why this goes through reflection.
    internal static class OwnAssets
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // Makes the object loadable under its own name and returns the reference the game's lists want.
        // Call it once the game's own file list is ready, for example from ZoneSystem.SetupLocations or later.
        internal static SoftReference<GameObject> Add(GameObject prefab)
        {
            object loader = Property(typeof(Runtime), "Loader").GetValue(null, null);
            return new SoftReference<GameObject>(AddTo(loader, prefab.name, prefab));
        }

        internal static AssetID AddTo(object loader, string name, UnityEngine.Object asset)
        {
            AssetID id = IdFor(name);
            FieldInfo listField = Field(loader.GetType(), "m_assetLoaders");
            var list = listField.GetValue(loader) as Array;
            var places = Field(loader.GetType(), "m_assetIDToLoaderIndex").GetValue(loader) as Dictionary<AssetID, int>;
            var files = Field(loader.GetType(), "m_bundleNameToLoaderIndex").GetValue(loader) as Dictionary<string, int>;
            if (list == null || places == null || files == null || files.Count == 0) throw new Exception("the game's file list isn't ready");

            string path = "TheGodsForgotten/" + name + ".prefab";
            Type entryType = list.GetType().GetElementType();
            int at;
            if (places.TryGetValue(id, out at))
            {
                // Already added earlier in this session. Anything else under our ID would be a clash.
                if ((string)Field(entryType, "m_assetPathInBundle").GetValue(list.GetValue(at)) == path) return id;
                throw new Exception("the ID made for " + name + " is already in use");
            }

            // An entry has to name one of the game's files, but that is only used for loading and unloading, which
            // never happens for ours. So any file will do.
            string anyFile = null;
            foreach (string f in files.Keys) { anyFile = f; break; }
            object entry = Activator.CreateInstance(entryType, id, new AssetLocation(anyFile, path));
            Field(entryType, "m_asset").SetValue(entry, asset);
            Field(entryType, "m_referenceCounter").SetValue(entry, new ReferenceCounter(1));

            Array longer = Array.CreateInstance(entryType, list.Length + 1);
            Array.Copy(list, longer, list.Length);
            longer.SetValue(entry, list.Length);
            listField.SetValue(loader, longer);
            places.Add(id, list.Length);
            return id;
        }

        // The same name always gives the same ID, on every PC.
        private static AssetID IdFor(string name)
        {
            unchecked
            {
                return new AssetID((uint)("TGF1" + name).GetStableHashCode(), (uint)("TGF2" + name).GetStableHashCode(),
                    (uint)("TGF3" + name).GetStableHashCode(), (uint)("TGF4" + name).GetStableHashCode());
            }
        }

        private static FieldInfo Field(Type type, string name)
        {
            FieldInfo f = type.GetField(name, Any);
            if (f == null) throw new Exception("the game's loader has changed: " + type.Name + "." + name + " is gone");
            return f;
        }

        private static PropertyInfo Property(Type type, string name)
        {
            PropertyInfo p = type.GetProperty(name, Any);
            if (p == null) throw new Exception("the game's loader has changed: " + type.Name + "." + name + " is gone");
            return p;
        }
    }
}
