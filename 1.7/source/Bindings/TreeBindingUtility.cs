using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Tie_to_Tree
{
    public enum TieTargetKind
    {
        None,
        Tree,
        Structure
    }

    public struct TreeCandidate
    {
        public Thing target;

        public IntVec3 cell;

        public float distance;
    }

    public static class TreeBindingUtility
    {
        public const float SearchRadius = 45f;

        public const float MinTreeGrowth = 0.8f;

        private const int PreselectionPool = 24;

        private const int MinPerKind = 3;

        private const int CandidateCacheTicks = 250;

        private const int MaxCachedEntries = 64;

        private static readonly Dictionary<long, KeyValuePair<int, bool>> candidateCache = new Dictionary<long, KeyValuePair<int, bool>>();

        private static readonly List<TreeCandidate> poolTrees = new List<TreeCandidate>(PreselectionPool + 1);

        private static readonly List<TreeCandidate> poolStructures = new List<TreeCandidate>(PreselectionPool + 1);

        private static readonly List<TreeCandidate> reachTrees = new List<TreeCandidate>();

        private static readonly List<TreeCandidate> reachStructures = new List<TreeCandidate>();

        private static readonly List<TreeCandidate> leftover = new List<TreeCandidate>();

        private static readonly Comparison<TreeCandidate> distanceComparison = (a, b) => a.distance.CompareTo(b.distance);

        private static List<ThingDef> structureDefs;

        private static HashSet<ThingDef> structureDefSet;

        public static List<ThingDef> StructureDefs
        {
            get
            {
                if (structureDefs == null)
                {
                    BuildStructureDefs();
                }

                return structureDefs;
            }
        }

        private static void BuildStructureDefs()
        {
            List<ThingDef> list = new List<ThingDef>();
            HashSet<ThingDef> set = new HashSet<ThingDef>();
            List<ThingDef> all = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < all.Count; i++)
            {
                ThingDef def = all[i];
                if (!def.HasModExtension<TieTargetExtension>())
                {
                    continue;
                }

                if (def.category != ThingCategory.Building || def.Size != IntVec2.One || def.passability == Traversability.Impassable)
                {
                    Logger.Warning("Skipped tie target " + def.defName + ": it must be a 1x1 passable building.");
                    continue;
                }

                list.Add(def);
                set.Add(def);
            }

            structureDefSet = set;
            structureDefs = list;
        }

        public static bool IsTreeDef(Plant plant)
        {
            return plant != null
                && plant.def.plant != null
                && plant.def.plant.IsTree
                && !plant.def.plant.isStump
                && !(plant is DeadPlant);
        }

        public static bool IsStructureTarget(Thing thing)
        {
            if (!(thing is Building) || thing is Building_TreeRestraint)
            {
                return false;
            }

            if (structureDefs == null)
            {
                BuildStructureDefs();
            }

            return structureDefSet.Contains(thing.def);
        }

        public static TieTargetKind GetKind(Thing thing)
        {
            if (thing is Plant plant)
            {
                return IsTreeDef(plant) ? TieTargetKind.Tree : TieTargetKind.None;
            }

            return IsStructureTarget(thing) ? TieTargetKind.Structure : TieTargetKind.None;
        }

        public static bool IsTieTarget(Thing thing)
        {
            return GetKind(thing) != TieTargetKind.None;
        }

        public static bool IsBindingTargetIntact(Thing target, Map expectedMap)
        {
            return target != null
                && !target.Destroyed
                && target.Spawned
                && target.Map == expectedMap
                && IsTieTarget(target)
                && !target.IsBurning();
        }

        public static bool IsTargetUsable(Thing target, Pawn captor, Pawn prisoner)
        {
            if (target == null || !target.Spawned || target.Destroyed)
            {
                return false;
            }

            TieTargetKind kind = GetKind(target);
            if (kind == TieTargetKind.None)
            {
                return false;
            }

            return IsTargetUsable(target, kind, captor, prisoner);
        }

        private static bool IsTargetUsable(Thing target, TieTargetKind kind, Pawn captor, Pawn prisoner)
        {
            if (target.IsBurning() || target.Position.Fogged(target.Map))
            {
                return false;
            }

            if (kind == TieTargetKind.Tree)
            {
                Plant plant = (Plant)target;
                if (plant.Growth < MinTreeGrowth || plant.Dying)
                {
                    return false;
                }
            }
            else if (target.Faction != Faction.OfPlayer || target.HitPoints <= 0)
            {
                return false;
            }

            if (captor != null && target.IsForbidden(captor))
            {
                return false;
            }

            if (TreeBindingRegistry.TryGetByTarget(target, out TreeBinding owner) && owner.prisoner != prisoner)
            {
                return false;
            }

            return true;
        }

        public static bool IsCellUsable(IntVec3 cell, Map map, Pawn captor, Pawn prisoner, Thing host)
        {
            if (!cell.InBounds(map) || !cell.Walkable(map) || cell.Fogged(map))
            {
                return false;
            }

            List<Thing> things = cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Building && things[i] != host)
                {
                    return false;
                }
            }

            if (cell.ContainsStaticFire(map))
            {
                return false;
            }

            if (captor != null)
            {
                if (cell.IsForbidden(captor) || cell.GetDangerFor(captor, map) == Danger.Deadly)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool TryFindTieCell(Thing target, Pawn captor, Pawn prisoner, out IntVec3 cell)
        {
            cell = target.Position;
            if (!IsCellUsable(cell, target.Map, captor, prisoner, target))
            {
                return false;
            }

            return captor == null || captor.CanReserve(cell);
        }

        public static bool HasAnyCandidate(Pawn captor, Pawn prisoner)
        {
            int now = Find.TickManager.TicksGame;
            long key = ((long)captor.thingIDNumber << 32) | (uint)prisoner.thingIDNumber;
            if (candidateCache.TryGetValue(key, out KeyValuePair<int, bool> cached) && now - cached.Key < CandidateCacheTicks && now >= cached.Key)
            {
                return cached.Value;
            }

            if (candidateCache.Count >= MaxCachedEntries)
            {
                candidateCache.Clear();
            }

            bool result = FindCandidates(captor, prisoner, 1).Count > 0;
            candidateCache[key] = new KeyValuePair<int, bool>(now, result);
            return result;
        }

        public static List<TreeCandidate> FindCandidates(Pawn captor, Pawn prisoner, int max)
        {
            List<TreeCandidate> result = new List<TreeCandidate>(max);
            Map map = captor.Map;
            if (map == null || !prisoner.Spawned || max <= 0)
            {
                return result;
            }

            TreeBindingRegistry.TryGet(prisoner, out TreeBinding current);
            Thing currentTarget = current?.target;
            IntVec3 origin = prisoner.Position;
            float maxDistanceSquared = SearchRadius * SearchRadius;

            poolTrees.Clear();
            poolStructures.Clear();
            CollectPool(map.listerThings.ThingsInGroup(ThingRequestGroup.Plant), TieTargetKind.Tree, captor, prisoner, currentTarget, origin, maxDistanceSquared, poolTrees);
            List<ThingDef> defs = StructureDefs;
            for (int i = 0; i < defs.Count; i++)
            {
                CollectPool(map.listerThings.ThingsOfDef(defs[i]), TieTargetKind.Structure, captor, prisoner, currentTarget, origin, maxDistanceSquared, poolStructures);
            }

            int quota = Math.Min(MinPerKind, max / 2);
            if (quota == 0)
            {
                poolTrees.AddRange(poolStructures);
                poolTrees.Sort(distanceComparison);
                FillReachable(poolTrees, captor, max, result);
                poolTrees.Clear();
                poolStructures.Clear();
                return result;
            }

            reachTrees.Clear();
            reachStructures.Clear();
            leftover.Clear();
            FillReachable(poolTrees, captor, max, reachTrees);
            FillReachable(poolStructures, captor, max, reachStructures);

            int treeTake = Math.Min(quota, reachTrees.Count);
            int structureTake = Math.Min(quota, reachStructures.Count);
            for (int i = 0; i < treeTake; i++)
            {
                result.Add(reachTrees[i]);
            }

            for (int i = 0; i < structureTake; i++)
            {
                result.Add(reachStructures[i]);
            }

            for (int i = treeTake; i < reachTrees.Count; i++)
            {
                InsertSorted(leftover, reachTrees[i]);
            }

            for (int i = structureTake; i < reachStructures.Count; i++)
            {
                InsertSorted(leftover, reachStructures[i]);
            }

            for (int i = 0; i < leftover.Count && result.Count < max; i++)
            {
                result.Add(leftover[i]);
            }

            result.Sort(distanceComparison);
            poolTrees.Clear();
            poolStructures.Clear();
            reachTrees.Clear();
            reachStructures.Clear();
            leftover.Clear();
            return result;
        }

        private static void CollectPool(List<Thing> things, TieTargetKind kind, Pawn captor, Pawn prisoner, Thing currentTarget, IntVec3 origin, float maxDistanceSquared, List<TreeCandidate> pool)
        {
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                float distance = (thing.Position - origin).LengthHorizontalSquared;
                if (distance > maxDistanceSquared || (pool.Count >= PreselectionPool && distance >= pool[pool.Count - 1].distance))
                {
                    continue;
                }

                if (thing == currentTarget || GetKind(thing) != kind)
                {
                    continue;
                }

                if (!thing.Spawned || thing.Destroyed || !IsTargetUsable(thing, kind, captor, prisoner) || !TryFindTieCell(thing, captor, prisoner, out IntVec3 cell))
                {
                    continue;
                }

                InsertSorted(pool, new TreeCandidate { target = thing, cell = cell, distance = distance });
                if (pool.Count > PreselectionPool)
                {
                    pool.RemoveAt(pool.Count - 1);
                }
            }
        }

        private static void FillReachable(List<TreeCandidate> pool, Pawn captor, int max, List<TreeCandidate> output)
        {
            for (int i = 0; i < pool.Count && output.Count < max; i++)
            {
                if (captor.CanReach(pool[i].cell, PathEndMode.OnCell, Danger.Deadly))
                {
                    output.Add(pool[i]);
                }
            }
        }

        private static void InsertSorted(List<TreeCandidate> pool, TreeCandidate candidate)
        {
            int index = pool.Count;
            while (index > 0 && pool[index - 1].distance > candidate.distance)
            {
                index--;
            }

            pool.Insert(index, candidate);
        }

        public static bool NeedsAcceptanceRoll(Pawn target)
        {
            return !target.IsPrisonerOfColony;
        }

        public static bool RequiresDraftedCaptor(Pawn target)
        {
            return target.Faction == Faction.OfPlayer && !target.IsPrisonerOfColony;
        }

        public static string DescribeTarget(Thing target)
        {
            return target.LabelNoCount;
        }
    }
}
