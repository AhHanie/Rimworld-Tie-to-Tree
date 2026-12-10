using HarmonyLib;
using RimWorld;
using Verse;

namespace Tie_to_Tree
{
    [HarmonyPatch(typeof(Building), nameof(Building.DeSpawn))]
    public static class Patch_Building_DeSpawn
    {
        public static void Prefix(Building __instance)
        {
            if (TreeBindingRegistry.Count == 0 || !TreeBindingRegistry.TryGetByTarget(__instance, out TreeBinding binding))
            {
                return;
            }

            MapComponent_TreeBindings.Untie(binding, UnbindReason.TargetLost, true);
        }
    }
}
