// ★ v1.0.3 (user feedback, issue 10): the game side of RideSafetyRules - reads the size a buff gives its bearer.
using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.Designers.Mechanics.Buffs;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Enums;
using Kingmaker.UnitLogic.Buffs;
using Kingmaker.UnitLogic.Buffs.Blueprints;

namespace CompanionAI_Pathfinder.Tactics
{
    internal static class RideSafety
    {
        /// <summary>What a buff does to its bearer's size (ChangeUnitSize, Polymorph): a fixed size, a shift, or neither.</summary>
        private sealed class SizeChange
        {
            public bool Polymorph;
            public Size? Fixed;
            public int? Shift;
        }

        private static readonly SizeChange None = new SizeChange();
        private static readonly Dictionary<BlueprintBuff, SizeChange> Changes = new Dictionary<BlueprintBuff, SizeChange>();
        private static readonly System.Reflection.FieldInfo TypeField = HarmonyLib.AccessTools.Field(typeof(ChangeUnitSize), "m_Type");

        /// <summary>The buff would end the ride <paramref name="bearer"/> is part of, as rider or as mount.</summary>
        internal static bool EndsRide(BlueprintBuff buff, UnitEntityData bearer)
        {
            if (buff == null || bearer == null) return false;
            try
            {
                var mount = bearer.RiderPart?.SaddledUnit;
                var other = mount ?? bearer.SaddledPart?.Rider;
                if (other == null) return false;
                var change = ChangeOf(buff);
                if (ReferenceEquals(change, None)) return false;
                int? size = change.Fixed.HasValue ? (int)change.Fixed.Value
                          : change.Shift.HasValue ? (int)bearer.OriginalSize.Shift(change.Shift.Value, Size.Fine) : (int?)null;
                return RideSafetyRules.Ends(mount == null, change.Polymorph, size, (int)other.State.Size);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Mounted] {buff.name} on {bearer.CharacterName}: {ex.Message}");
                return false;
            }
        }

        /// <summary>The first of <paramref name="buffs"/> that would end the ride; null when none does.</summary>
        internal static BlueprintBuff EndingRide(IEnumerable<BlueprintBuff> buffs, UnitEntityData bearer)
        {
            if (buffs == null || bearer == null || bearer.RiderPart == null && bearer.SaddledPart == null) return null;
            foreach (var buff in buffs)
                if (EndsRide(buff, bearer)) return buff;
            return null;
        }

        private static SizeChange ChangeOf(BlueprintBuff buff)
        {
            if (Changes.TryGetValue(buff, out var known)) return known;
            var change = None;
            var form = buff.GetComponent<Polymorph>();
            var size = buff.GetComponent<ChangeUnitSize>();
            if (form != null) change = new SizeChange { Polymorph = true, Fixed = form.Size };
            else if (size != null && TypeField != null)
                change = Convert.ToInt32(TypeField.GetValue(size)) == 0 ? new SizeChange { Shift = size.SizeDelta }
                                                                        : new SizeChange { Fixed = size.Size };
            Changes[buff] = change;
            return change;
        }
    }
}
