using System;

namespace TheGodsForgotten
{
    // Marks a feature class so the mod finds and starts it by itself.
    //
    // A feature is a static class with an Init(ConfigFile) method that binds its settings and
    // patches the game. Put [Feature(order)] on it and Plugin.cs starts it; nothing else to edit.
    // Order decides who starts first (lower first). Leave gaps (10, 20, 30...) so new ones fit between.
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    internal sealed class FeatureAttribute : Attribute
    {
        public readonly int Order;

        public FeatureAttribute(int order)
        {
            Order = order;
        }
    }
}
