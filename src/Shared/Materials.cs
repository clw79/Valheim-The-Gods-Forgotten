namespace TheGodsForgotten
{
    // For our own tables that you pay with materials: how many do you have, and take them.
    //
    // By itself this is only your bag. While Counting is above 0, features that craft from somewhere else (CraftFromChests)
    // answer for their storage too, the same way they do for the game's own crafting. So a table that uses this gets
    // chests without knowing about them, and still works when that feature is off.
    internal static class Materials
    {
        internal static int Counting { get; private set; }

        internal static int Count(Inventory bag, string name)
        {
            Counting++;
            try { return bag.CountItems(name); }
            finally { Counting--; }
        }

        // Your bag first, then the rest from storage. Check with Count that there is enough before you call this.
        internal static void Take(Inventory bag, string name, int amount)
        {
            Counting++;
            try { bag.RemoveItem(name, amount); }
            finally { Counting--; }
        }
    }
}
