using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SoftReferenceableAssets;
using SoftReferenceableAssets.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TheGodsForgotten
{
    // Lets the game "load" things this mod makes in memory, such as our own places in the world.
    //
    // The game doesn't keep its locations in memory. It keeps an ID for each one (a SoftReference) and asks one
    // loader, SoftReferenceableAssets.Runtime.Loader, to fetch the real object from the game files when somebody
    // comes near. Our objects aren't in the game files, so the loader would not know their IDs.
    //
    // We put ourselves in front of that loader: a request for one of our IDs is answered here, straight from
    // memory, and every other request goes on to the game's own loader unchanged.
    internal sealed class OwnAssets : IAssetLoader
    {
        private static readonly Dictionary<AssetID, GameObject> Ours = new Dictionary<AssetID, GameObject>();
        private static OwnAssets _installed;

        private readonly IAssetLoader _game;

        private OwnAssets(IAssetLoader game) { _game = game; }

        // Makes the prefab loadable under its own name and returns the reference the game's lists want.
        // Call it once the game's own file list is ready, for example from ZoneSystem.SetupLocations or later.
        internal static SoftReference<GameObject> Add(GameObject prefab)
        {
            Install();
            AssetID id = IdFor(prefab.name);
            if (!Ours.ContainsKey(id) && _installed._game.IsAvailable(id))
                throw new Exception("the ID made for " + prefab.name + " is already used by the game");
            Ours[id] = prefab;
            return new SoftReference<GameObject>(id);
        }

        private static void Install()
        {
            // Reading the property first makes the game create its own loader if it hasn't yet.
            MethodInfo getter = AccessTools.PropertyGetter(typeof(Runtime), "Loader");
            FieldInfo field = AccessTools.Field(typeof(Runtime), "s_assetLoader");
            if (getter == null || field == null) throw new Exception("the game's asset loader has changed");
            var current = getter.Invoke(null, null) as IAssetLoader;
            if (current == null) throw new Exception("the game's asset loader was not found");
            if (ReferenceEquals(current, _installed)) return;
            _installed = new OwnAssets(current);
            field.SetValue(null, _installed);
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

        private static bool Mine(AssetID id) { return Ours.ContainsKey(id); }

        // ---------------------------------------------------------------- answered here for our own objects

        // Ours are always in memory, so there is nothing to count, wait for or unload.
        public void IncrementReferenceCounter(AssetID id) { if (!Mine(id)) _game.IncrementReferenceCounter(id); }
        public LoadResult Load(AssetID id) { return Mine(id) ? LoadResult.Succeeded : _game.Load(id); }
        public void LoadAsync(AssetID id) { if (!Mine(id)) _game.LoadAsync(id); }
        public void WaitForLoadToComplete(AssetID id) { if (!Mine(id)) _game.WaitForLoadToComplete(id); }
        public void Release(AssetID id) { if (!Mine(id)) _game.Release(id); }
        public bool IsAvailable(AssetID id) { return Mine(id) || _game.IsAvailable(id); }
        public bool IsLoading(AssetID id) { return !Mine(id) && _game.IsLoading(id); }
        public bool IsLoaded(AssetID id) { return Mine(id) || _game.IsLoaded(id); }

        public void CallbackWhenLoaded(AssetID id, LoadedHandler callback)
        {
            if (!Mine(id)) _game.CallbackWhenLoaded(id, callback);
            else if (callback != null) callback(id, LoadResult.Succeeded);
        }

        public T Get<T>(AssetID id) where T : Object
        {
            GameObject prefab;
            return Ours.TryGetValue(id, out prefab) ? prefab as T : _game.Get<T>(id);
        }

        public string GetName(AssetID id)
        {
            GameObject prefab;
            return Ours.TryGetValue(id, out prefab) ? prefab.name : _game.GetName(id);
        }

        public string GetPath(AssetID id)
        {
            GameObject prefab;
            return Ours.TryGetValue(id, out prefab) ? "TheGodsForgotten/" + prefab.name + ".prefab" : _game.GetPath(id);
        }

        // ---------------------------------------------------------------- only ever about the game's own files

        public LoadResult SwapLoad(AssetID load, AssetID unload) { return _game.SwapLoad(load, unload); }
        public LoadResult SwapLoad(AssetID load, AssetID[] unload) { return _game.SwapLoad(load, unload); }
        public LoadResult SwapLoad(AssetID[] load, AssetID[] unload) { return _game.SwapLoad(load, unload); }
        public void LoadScene(AssetID id, LoadSceneMode mode) { _game.LoadScene(id, mode); }
        public void LoadScene(string name, LoadSceneMode mode) { _game.LoadScene(name, mode); }
        public ILoadSceneAsyncOperation LoadSceneAsync(AssetID id, LoadSceneMode mode) { return _game.LoadSceneAsync(id, mode); }
        public ILoadSceneAsyncOperation LoadSceneAsync(string name, LoadSceneMode mode) { return _game.LoadSceneAsync(name, mode); }
        public Dictionary<string, AssetID> GetAllAssetPathsMappedToAssetID() { return _game.GetAllAssetPathsMappedToAssetID(); }
    }
}
