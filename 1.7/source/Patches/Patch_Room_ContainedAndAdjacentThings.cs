using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace Tie_to_Tree
{
    [HarmonyPatch]
    public static class Patch_Room_ContainedAndAdjacentThings
    {
        public static bool Prepare()
        {
            if (TargetMethod() != null)
            {
                return true;
            }

            Logger.Warning("Room.ContainedAndAdjacentThings getter not found; indoor tie anchors will count as room contents.");
            return false;
        }

        public static MethodBase TargetMethod()
        {
            return AccessTools.PropertyGetter(typeof(Room), nameof(Room.ContainedAndAdjacentThings));
        }

        public static void Postfix(List<Thing> __result)
        {
            if (TreeBindingRegistry.Count == 0 || __result == null)
            {
                return;
            }

            for (int i = __result.Count - 1; i >= 0; i--)
            {
                if (__result[i] is Building_TreeRestraint)
                {
                    __result.RemoveAt(i);
                }
            }
        }
    }
}
