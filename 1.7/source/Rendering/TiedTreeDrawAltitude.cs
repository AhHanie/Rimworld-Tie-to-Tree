using RimWorld;
using Verse;

namespace Tie_to_Tree
{
    public static class TiedTreeDrawAltitude
    {
        public static bool TryGetLift(Pawn pawn, out float lift)
        {
            lift = 0f;
            return TreeBindingRegistry.Count != 0
                && TreeBindingRegistry.TryGet(pawn, out TreeBinding binding)
                && TryGetLift(pawn, binding, out lift);
        }

        public static bool TryGetLift(Pawn pawn, TreeBinding binding, out float lift)
        {
            lift = 0f;
            Thing target = binding.target;
            if (binding.removed || target == null || !target.Spawned || !pawn.Spawned || target.Map != pawn.Map)
            {
                return false;
            }

            if (pawn.GetPosture() == PawnPosture.Standing || pawn.CurrentBed() != binding.anchor)
            {
                return false;
            }

            float top = target.def.Altitude + Altitudes.AltInc;
            if (target is Plant)
            {
                top += Plant.TopVerticesAltitudeBias;
            }

            float needed = top - AltitudeLayer.LayingPawn.AltitudeFor();
            if (needed <= 0f)
            {
                return false;
            }

            lift = needed;
            return true;
        }
    }
}
