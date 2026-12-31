// ★ v1.0.6 review3: Kitchen Sink's firearms, asked of the installed mod's own public functions and never copied. Without the mod,
// or when its functions differ, every weapon stays what the game says it is.
// The mod's attack bonus (range, broken, not proficient), damage and critical range reach AI Control through the game's rules.
// What those rules cannot show in a preview is read here: the armour class a shot is made against (set on the attack roll itself),
// the misfire range, the explosion of a broken gun, a scatter weapon's cone, and the reload.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    internal static class ModdedFirearms
    {
        private const string AssemblyName = "KitchenSink";
        private const string TypeName = "KitchenSink.Items.Firearms";
        private const string StatsName = "KitchenSink.Items.RuleFirearmStats";

        private static readonly Lazy<Binding> Api = new Lazy<Binding>(Bind);
        private static bool s_Reported;

        private sealed class Binding
        {
            internal Func<ItemEntityWeapon, bool> IsFirearm;
            internal Func<UnitEntityData, ItemEntityWeapon, float, int> Increment;
            internal Func<UnitEntityData, UnitEntityData, float> DistanceFeet;
            internal Func<UnitEntityData, ItemEntityWeapon, bool> ScatterWanted;
            internal Func<UnitEntityData, Vector3, List<UnitEntityData>> InCone;
            internal Func<UnitEntityData, bool> IsReloading;
            internal Func<UnitEntityData, IEnumerable<ItemEntityWeapon>> Held;
            internal Func<ItemEntityWeapon, bool> IsBroken;
            internal Func<UnitEntityData, StatType, int> Dc;
            internal ConstructorInfo Stats;
            internal MethodInfo Trigger;
            internal PropertyInfo Misfire, Broken;
            internal FieldInfo Data, Burst;
        }

        /// <summary>A gun as it is now in its user's hands.</summary>
        internal sealed class Gun
        {
            internal int Misfire;
            internal bool Broken, Scatter;
            internal float BurstFeet = 5f;
        }

        private static readonly Dictionary<ItemEntityWeapon, Gun> Guns = new Dictionary<ItemEntityWeapon, Gun>();
        private static int s_Frame = -1;

        internal static bool Installed => Api.Value != null;

        internal static void ClearReads() => Guns.Clear();

        internal static bool IsFirearm(ItemEntityWeapon weapon)
        {
            var api = Api.Value;
            if (api == null || weapon == null) return false;
            try { return api.IsFirearm(weapon); }
            catch (Exception ex) { Report(ex); return false; }
        }

        /// <summary>The armour class a shot or a blow of <paramref name="weapon"/> is made against from where the unit stands.</summary>
        internal static AttackType AttackTypeOf(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon)
        {
            var native = weapon.Blueprint.AttackType;
            if (!IsFirearm(weapon)) return native;
            try
            {
                var api = Api.Value;
                return FirearmRules.AgainstTouch(api.Increment(unit, weapon, api.DistanceFeet(unit, target))) ? AttackType.RangedTouch : AttackType.Ranged;
            }
            catch (Exception ex) { Report(ex); return native; }
        }

        /// <summary>The gun's state, or null for any other weapon. Read once a frame.</summary>
        internal static Gun GunOf(UnitEntityData unit, ItemEntityWeapon weapon)
        {
            if (unit == null || !IsFirearm(weapon)) return null;
            if (Time.frameCount != s_Frame) { Guns.Clear(); s_Frame = Time.frameCount; }
            if (!Guns.TryGetValue(weapon, out var gun))
            {
                Guns[weapon] = gun = new Gun { Misfire = 1 };
                try
                {
                    var api = Api.Value;
                    var stats = api.Trigger.Invoke(null, new[] { api.Stats.Invoke(new object[] { unit, weapon }) });
                    gun.Misfire = (int)api.Misfire.GetValue(stats, null);
                    gun.Broken = (bool)api.Broken.GetValue(stats, null);
                    gun.Scatter = api.ScatterWanted(unit, weapon);
                    if (api.Data.GetValue(stats) is object data) gun.BurstFeet = Math.Max(5, (int)api.Burst.GetValue(data));
                }
                catch (Exception ex) { Report(ex); }
            }
            return gun;
        }

        internal static bool IsReloading(UnitEntityData unit)
        {
            var api = Api.Value;
            if (api == null || unit?.Buffs == null) return false;
            try { return api.IsReloading(unit); }
            catch (Exception ex) { Report(ex); return false; }
        }

        /// <summary>The broken gun Quick Clear would repair: the first broken one in the unit's hands.</summary>
        internal static ItemEntityWeapon BrokenGun(UnitEntityData unit)
        {
            var api = Api.Value;
            if (api == null || unit == null) return null;
            try { return api.Held(unit).FirstOrDefault(api.IsBroken); }
            catch (Exception ex) { Report(ex); return null; }
        }

        internal static ItemEntityWeapon HeldGun(UnitEntityData unit)
        {
            var api = Api.Value;
            if (api == null || unit == null) return null;
            try { return api.Held(unit).FirstOrDefault(); }
            catch (Exception ex) { Report(ex); return null; }
        }

        /// <summary>The save against a gunslinger's deed; 0 when it cannot be read.</summary>
        internal static int DeedDc(UnitEntityData unit, StatType stat)
        {
            try { return Api.Value?.Dc(unit, stat) ?? 0; }
            catch (Exception ex) { Report(ex); return 0; }
        }

        /// <summary>The enemies a scatter weapon's cone takes in when it is shot at <paramref name="aim"/>.</summary>
        internal static List<UnitEntityData> Cone(UnitEntityData unit, Vector3 aim)
        {
            try { return Api.Value?.InCone(unit, aim); }
            catch (Exception ex) { Report(ex); return null; }
        }

        internal static float DistanceFeet(UnitEntityData a, UnitEntityData b)
        {
            try { return Api.Value?.DistanceFeet(a, b) ?? float.MaxValue; }
            catch (Exception ex) { Report(ex); return float.MaxValue; }
        }

        private static Binding Bind()
        {
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == AssemblyName);
                return assembly == null ? null : Bind(assembly);
            }
            catch (Exception ex)
            {
                Main.Warning($"[Interop] Kitchen Sink's firearm functions differ from the ones AI Control knows ({ex.GetType().Name}: {ex.Message}); " +
                          "guns are priced as ordinary ranged weapons");
                return null;
            }
        }

        /// <summary>Every function by its exact shape; throws when one differs (tools/ProfileAudit asks it of the real DLL).</summary>
        private static Binding Bind(Assembly assembly)
        {
            var type = assembly.GetType(TypeName, true);
            var stats = assembly.GetType(StatsName, true);
            T Static<T>(string name, Type from = null) where T : class
            {
                var invoke = typeof(T).GetMethod("Invoke");
                var arguments = invoke.GetParameters().Select(p => p.ParameterType).ToArray();
                var method = (from ?? type).GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, arguments, null);
                if (method == null || !invoke.ReturnType.IsAssignableFrom(method.ReturnType)) throw new MissingMethodException(TypeName, name);
                return (T)(object)Delegate.CreateDelegate(typeof(T), method);
            }
            PropertyInfo Property(string name, Type result)
            {
                var property = stats.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                return property != null && property.PropertyType == result ? property : throw new MissingMemberException(StatsName, name);
            }
            var data = stats.GetField("Data", BindingFlags.Public | BindingFlags.Instance) ?? throw new MissingFieldException(StatsName, "Data");
            return new Binding
            {
                IsFirearm = Static<Func<ItemEntityWeapon, bool>>("IsFirearm"),
                Increment = Static<Func<UnitEntityData, ItemEntityWeapon, float, int>>("Increment"),
                DistanceFeet = Static<Func<UnitEntityData, UnitEntityData, float>>("DistanceFeet"),
                ScatterWanted = Static<Func<UnitEntityData, ItemEntityWeapon, bool>>("ScatterWanted"),
                InCone = Static<Func<UnitEntityData, Vector3, List<UnitEntityData>>>("InCone"),
                IsReloading = Static<Func<UnitEntityData, bool>>("IsReloading"),
                Held = Static<Func<UnitEntityData, IEnumerable<ItemEntityWeapon>>>("Held"),
                IsBroken = Static<Func<ItemEntityWeapon, bool>>("IsBroken"),
                Dc = Static<Func<UnitEntityData, StatType, int>>("Dc", assembly.GetType("KitchenSink.Gunslinger.Deeds", true)),
                Stats = stats.GetConstructor(new[] { typeof(UnitEntityData), typeof(ItemEntityWeapon) }) ?? throw new MissingMethodException(StatsName, ".ctor"),
                Trigger = typeof(Rulebook).GetMethods(BindingFlags.Public | BindingFlags.Static)
                                          .First(m => m.Name == "Trigger" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
                                          .MakeGenericMethod(stats),
                Misfire = Property("Misfire", typeof(int)),
                Broken = Property("Broken", typeof(bool)),
                Data = data,
                Burst = data.FieldType.GetField("BurstFeet", BindingFlags.Public | BindingFlags.Instance) ?? throw new MissingFieldException(data.FieldType.FullName, "BurstFeet")
            };
        }

        private static void Report(Exception ex)
        {
            if (s_Reported) return;
            s_Reported = true;
            var cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            Main.Warning($"[Interop] Kitchen Sink firearm read failed ({cause.GetType().Name}: {cause.Message}); the gun keeps its ordinary values");
        }
    }
}
