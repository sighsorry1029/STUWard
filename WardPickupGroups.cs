using System;
using System.Collections.Generic;
using ItemData = ItemDrop.ItemData;
using ItemType = ItemDrop.ItemData.ItemType;

namespace STUWard;

// Pickup-only selectors. No ObjectDB scan or per-prefab cache: modded item data
// can change after registration, and the pickup paths already have the ItemData.
internal static class WardPickupGroups
{
    [Flags]
    private enum Group : uint
    {
        None = 0,
        Sword = 1 << 0, Axe = 1 << 1, Club = 1 << 2, Knife = 1 << 3,
        Spear = 1 << 4, Polearm = 1 << 5, Fists = 1 << 6, Shield = 1 << 7,
        Pickaxe = 1 << 8, Tool = 1 << 9,
        Bow = 1 << 10, Crossbow = 1 << 11, Arrow = 1 << 12, Bolt = 1 << 13,
        Ammo = 1 << 14, Bomb = 1 << 15,
        ElementalMagic = 1 << 16, BloodMagic = 1 << 17,
        Helmet = 1 << 18, Chest = 1 << 19, Legs = 1 << 20,
        Cape = 1 << 21, Utility = 1 << 22, Trinket = 1 << 23,
        Melee = 1 << 24, Ranged = 1 << 25, Magic = 1 << 26, Equipment = 1 << 27
    }

    private static readonly Dictionary<string, Group> BuiltIn = new(StringComparer.Ordinal)
    {
        ["Melee"] = Group.Melee, ["Ranged"] = Group.Ranged,
        ["Magic"] = Group.Magic, ["Equipment"] = Group.Equipment,
        ["sword"] = Group.Sword, ["axe"] = Group.Axe, ["club"] = Group.Club,
        ["knife"] = Group.Knife, ["spear"] = Group.Spear, ["polearm"] = Group.Polearm,
        ["fists"] = Group.Fists, ["shield"] = Group.Shield,
        ["pickaxe"] = Group.Pickaxe, ["tool"] = Group.Tool,
        ["bow"] = Group.Bow, ["crossbow"] = Group.Crossbow,
        ["arrow"] = Group.Arrow, ["bolt"] = Group.Bolt,
        ["ammo"] = Group.Ammo, ["bomb"] = Group.Bomb,
        ["elementalmagic"] = Group.ElementalMagic, ["bloodmagic"] = Group.BloodMagic,
        ["helmet"] = Group.Helmet, ["chest"] = Group.Chest, ["legs"] = Group.Legs,
        ["cape"] = Group.Cape, ["utility"] = Group.Utility, ["trinket"] = Group.Trinket
    };

    // Both the authoritative file parser and synchronized policy parser call this.
    internal static Dictionary<string, List<string>> ValidateDefinitions(Dictionary<string, List<string>>? definitions)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (definitions == null) return result;
        if (definitions.Count > 128) throw new FormatException("item_prefab_policy.groups exceeds 128 groups.");
        var memberCount = 0;
        foreach (var entry in definitions)
        {
            var name = entry.Key.Trim();
            if (name.Length == 0 || name.Length > 256 || name.IndexOf(':') >= 0 ||
                name.EndsWith("(Clone)", StringComparison.Ordinal) || BuiltIn.ContainsKey(name))
                throw new FormatException($"Invalid or reserved pickup group name '{entry.Key}'.");
            if (result.ContainsKey(name)) throw new FormatException($"Duplicate pickup group name '{name}'.");
            if (entry.Value == null) throw new FormatException($"Pickup group '{name}' must be a prefab list; use [] for an empty group.");
            memberCount += entry.Value.Count;
            if (memberCount > 4096) throw new FormatException("item_prefab_policy.groups exceeds 4096 total prefab entries.");
            foreach (var member in entry.Value)
            {
                if (string.IsNullOrWhiteSpace(member) || member.Length > 256 || NormalizePrefabName(member).Length == 0)
                    throw new FormatException($"Pickup group '{name}' contains an empty or overlong prefab name.");
            }
            result.Add(name, entry.Value);
        }
        return result;
    }

    internal sealed class RuleSet
    {
        private readonly HashSet<string> _prefabs = new(StringComparer.OrdinalIgnoreCase);
        private readonly Group _groups;

        internal RuleSet(IEnumerable<string>? entries, Dictionary<string, List<string>> definitions)
        {
            if (entries == null) return;
            // Bow (prefab) and bow (group) are distinct selectors, in any order.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                var token = entry.Trim();
                if (!seen.Add(token)) continue;
                // Exact group spelling wins. Every other token is a literal
                // prefab, using the existing case-insensitive name comparison.
                if (BuiltIn.TryGetValue(token, out var group)) _groups |= group;
                else if (definitions.TryGetValue(token, out var members))
                {
                    // Members are literal prefabs, never recursive group references.
                    foreach (var member in members) _prefabs.Add(NormalizePrefabName(member));
                }
                else
                {
                    var name = NormalizePrefabName(token);
                    if (name.Length != 0) _prefabs.Add(name);
                }
            }
        }

        internal bool HasRules => _prefabs.Count != 0 || _groups != Group.None;

        internal bool Matches(string prefabName, ItemData? item) =>
            _prefabs.Contains(prefabName) ||
            (_groups != Group.None && item?.m_shared != null && (Classify(item.m_shared) & _groups) != 0);

    }

    internal static string NormalizePrefabName(string prefabName)
    {
        prefabName = prefabName.Trim();
        if (prefabName.EndsWith("(Clone)", StringComparison.Ordinal))
            prefabName = prefabName.Substring(0, prefabName.Length - "(Clone)".Length).Trim();
        return prefabName;
    }

    private static Group Classify(ItemData.SharedData item)
    {
        var result = Group.None;
        var skill = item.m_skillType;
        var attack = item.m_attack;
        var hasAttack = !string.IsNullOrWhiteSpace(attack?.m_attackAnimation);
        var damagingAttack = hasAttack && item.m_damages.GetTotalDamage() > 0f;
        if (damagingAttack)
        {
            result |= skill switch
            {
                Skills.SkillType.Swords => Group.Sword,
                Skills.SkillType.Axes => Group.Axe,
                Skills.SkillType.Clubs => Group.Club,
                Skills.SkillType.Knives => Group.Knife,
                Skills.SkillType.Spears => Group.Spear,
                Skills.SkillType.Polearms => Group.Polearm,
                Skills.SkillType.Unarmed => Group.Fists,
                Skills.SkillType.Bows => Group.Bow,
                Skills.SkillType.ElementalMagic => Group.ElementalMagic,
                _ => Group.None
            };
        }
        if (TypeOrAttach(item, ItemType.Attach_Atgeir)) result |= Group.Polearm;
        if (TypeOrAttach(item, ItemType.Shield) || skill == Skills.SkillType.Blocking) result |= Group.Shield;
        if (skill == Skills.SkillType.Pickaxes) result |= Group.Pickaxe;
        if (item.m_itemType == ItemType.Tool || TypeOrAttach(item, ItemType.Torch) ||
            skill is Skills.SkillType.Pickaxes or Skills.SkillType.Fishing or Skills.SkillType.Farming)
            result |= Group.Tool;

        var ammo = item.m_itemType is ItemType.Ammo or ItemType.AmmoNonEquipable;
        var ammoType = item.m_ammoType ?? string.Empty;
        if (ammo)
        {
            result |= Group.Ammo;
            if (string.Equals(ammoType, "$ammo_arrows", StringComparison.Ordinal)) result |= Group.Arrow;
            if (string.Equals(ammoType, "$ammo_bolts", StringComparison.Ordinal)) result |= Group.Bolt;
            if (!string.Equals(ammoType, "$item_fishingbait", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(ammoType, "mead", StringComparison.OrdinalIgnoreCase) &&
                ammoType.IndexOf("spell", StringComparison.OrdinalIgnoreCase) < 0)
                result |= Group.Ranged;
        }
        if (item.m_itemType == ItemType.Bow &&
            skill is not (Skills.SkillType.Crossbows or Skills.SkillType.ElementalMagic or Skills.SkillType.BloodMagic))
            result |= Group.Bow;
        if (!ammo && skill == Skills.SkillType.Crossbows && (item.m_itemType == ItemType.Bow || hasAttack))
            result |= Group.Crossbow;
        if (item.m_itemType == ItemType.OneHandedWeapon && item.m_animationState == ItemData.AnimationState.Unarmed &&
            attack?.m_attackType == Attack.AttackType.Projectile && attack.m_attackAnimation == "throw_bomb")
            result |= Group.Bomb;
        if ((result & (Group.Bow | Group.Crossbow | Group.Bomb)) != 0) result |= Group.Ranged;

        if (skill is Skills.SkillType.ElementalMagic or Skills.SkillType.BloodMagic) result |= Group.Magic;
        if (skill == Skills.SkillType.BloodMagic && hasAttack) result |= Group.BloodMagic;
        const Group melee = Group.Sword | Group.Axe | Group.Club | Group.Knife | Group.Spear |
                            Group.Polearm | Group.Fists | Group.Shield | Group.Pickaxe | Group.Tool;
        if ((result & (Group.Ranged | Group.Magic)) == 0 && (result & melee) != 0) result |= Group.Melee;

        if (TypeOrAttach(item, ItemType.Helmet)) result |= Group.Helmet;
        if (TypeOrAttach(item, ItemType.Chest)) result |= Group.Chest;
        if (TypeOrAttach(item, ItemType.Legs)) result |= Group.Legs;
        if (TypeOrAttach(item, ItemType.Shoulder)) result |= Group.Cape;
        if (TypeOrAttach(item, ItemType.Utility)) result |= Group.Utility;
        if (TypeOrAttach(item, ItemType.Trinket)) result |= Group.Trinket;
        if ((result & (Group.Helmet | Group.Chest | Group.Legs | Group.Cape | Group.Utility | Group.Trinket)) != 0)
            result |= Group.Equipment;
        return result;
    }

    private static bool TypeOrAttach(ItemData.SharedData item, ItemType type) =>
        item.m_itemType == type || item.m_attachOverride == type;
}
