using System.Reflection;

// Runs the compiled selectors and YAML validation against ORIGINAL game data
// types, without a Unity scene, fake game assembly or ServerSync initialization.
internal static class PickupGroupChecks
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    internal static void Run(Assembly mod, Assembly game, Action<bool, string> check)
    {
        var service = mod.GetType("STUWard.ManagedWardConfigFileService", true)!;
        var parser = service.GetMethod("TryParseYaml", Static)!;
        var dataType = mod.GetType("STUWard.ManagedWardConfigFileService+ManagedWardItemPrefabPolicyYaml", true)!;
        var deserializer = service.GetField("Deserializer", Static)!.GetValue(null)!;
        var deserialize = deserializer.GetType().GetMethod("Deserialize", new[] { typeof(string), typeof(Type) })!;
        var validate = service.GetMethod("ValidateItemPrefabPolicy", Static)!;
        var groupType = mod.GetType("STUWard.WardPickupGroups", true)!;
        var normalize = groupType.GetMethod("NormalizePrefabName", Static)!;
        var ruleType = mod.GetType("STUWard.WardPickupGroups+RuleSet", true)!;
        var matches = ruleType.GetMethod("Matches", Instance)!;
        var hasRules = ruleType.GetProperty("HasRules", Instance)!;
        var itemType = game.GetType("ItemDrop+ItemData", true)!;
        var sharedType = game.GetType("ItemDrop+ItemData+SharedData", true)!;
        var attackType = game.GetType("Attack", true)!;

        object Parse(string yaml, bool expected = true)
        {
            object?[] args = { yaml, null, null };
            bool accepted = (bool)parser.Invoke(null, args)!;
            check(accepted == expected, "Pickup YAML acceptance: " + yaml + " / " + args[2]);
            return args[1]!;
        }
        string PolicyYaml(object snapshot) =>
            (string)snapshot.GetType().GetProperty("ItemPrefabPolicyYaml", Instance)!.GetValue(snapshot)!;
        (object White, object Black) Rules(string document)
        {
            // The exact serialized policy payload sent to clients, not a separate
            // test parser or handcrafted matcher implementation.
            var payload = PolicyYaml(Parse(document));
            var data = deserialize.Invoke(deserializer, new object[] { payload, dataType });
            object?[] args = { data, null, null };
            validate.Invoke(null, args);
            return (args[1]!, args[2]!);
        }
        bool Match(object rules, string prefab, object? item) =>
            (bool)matches.Invoke(rules, new[] { normalize.Invoke(null, new object[] { prefab }), item })!;
        bool HasRules(object rules) => (bool)hasRules.GetValue(rules)!;
        object Select(string token) => Rules("item_prefab_policy: {pickup_whitelist: ['" + token + "']}").White;
        void Field(object obj, string name, object value)
        {
            var field = obj.GetType().GetField(name)!;
            field.SetValue(obj, field.FieldType.IsEnum ? Enum.Parse(field.FieldType, (string)value) : value);
        }
        object Shared(object item) => itemType.GetField("m_shared")!.GetValue(item)!;
        object Item(string kind, string skill = "None", bool attack = false, float damage = 0,
            string ammo = "", string attach = "None", string animation = "OneHanded", bool bomb = false)
        {
            var item = Activator.CreateInstance(itemType)!;
            var shared = Activator.CreateInstance(sharedType)!;
            Field(item, "m_shared", shared);
            Field(shared, "m_itemType", kind);
            Field(shared, "m_skillType", skill);
            Field(shared, "m_attachOverride", attach);
            Field(shared, "m_animationState", animation);
            Field(shared, "m_ammoType", ammo);
            if (attack)
            {
                // Attack's constructor creates a native AnimationCurve. The
                // selector only reads these two public managed data fields.
                var attackData = System.Runtime.Serialization.FormatterServices.GetUninitializedObject(attackType);
                Field(attackData, "m_attackAnimation", bomb ? "throw_bomb" : "attack_fixture");
                Field(attackData, "m_attackType", bomb ? "Projectile" : "Horizontal");
                Field(shared, "m_attack", attackData);
            }
            var damageField = sharedType.GetField("m_damages")!;
            var damageData = Activator.CreateInstance(damageField.FieldType)!;
            Field(damageData, "m_pierce", damage);
            damageField.SetValue(shared, damageData);
            return item;
        }

        var spear = Item("OneHandedWeapon", "Spears", attack: true, damage: 20);
        var axe = Item("OneHandedWeapon", "Axes", attack: true, damage: 20);
        var wood = Item("Material", "Swords"); // Game defaults must not turn Wood into a sword.
        var generated = (string)service.GetMethod("GetDefaultConfigFileContents", Static)!.Invoke(null, null)!;
        var defaults = Rules(generated);
        check(Match(defaults.White, "Wood", wood) && !Match(defaults.White, "ModSpear", spear), "Default Wood-only whitelist changed");
        check(!HasRules(defaults.Black), "Default blacklist changed");
        var defaultData = deserialize.Invoke(deserializer, new object[] { PolicyYaml(Parse(generated)), dataType })!;
        check(((IEnumerable<string>)dataType.GetProperty("BlockedItemPrefabs")!.GetValue(defaultData)!).SequenceEqual(
            new[] { "kg_TameableCollector", "PalStone", "PalStoneSpeed", "PalStoneArmour", "PalStoneHeal", "FLG_TamingOrb" }),
            "Default blocked-item list changed");
        check(Match(defaults.White, " wood(Clone) ", null), "Literal clone/case normalization changed");
        check(!Match(defaults.White, "WoodFine", wood), "Exact prefab matching became a prefix match");
        var empty = Rules("item_prefab_policy: {pickup_whitelist: [], pickup_blacklist: []}");
        check(!HasRules(empty.White) && !HasRules(empty.Black), "Empty rules have unexpected matches");
        check(!HasRules(Select("(Clone)")), "Normalized-empty legacy entry stopped being ignored");
        check(Match(Select("FutureModItem"), "FutureModItem", null), "Unknown names must remain usable exact prefabs");

        const string groups = "item_prefab_policy:\n  groups:\n    Travel: [ModSpear, AxeStone]\n    Literal: [Melee, Travel]\n    Empty: []\n  pickup_whitelist: [Travel]\n  pickup_blacklist: [Equipment]\n";
        var custom = Rules(groups);
        check(Match(custom.White, "modspear(Clone)", null) && Match(custom.White, "AxeStone", axe), "Custom group lost prefab identities in sync payload");
        check(!Match(custom.White, "OtherSpear", spear), "Custom group classified instead of matching literal members");
        check(HasRules(custom.Black), "Group-only blacklist must activate pickup guards");
        check(Match(custom.Black, "OtherHelmet", Item("Helmet")), "Group-only blacklist lost Equipment");
        check(!Match(custom.Black, "ModSpear", spear), "Whitelist entries leaked into blacklist");
        var flat = Rules(groups.Replace("pickup_whitelist: [Travel]", "pickup_whitelist: [Literal]")).White;
        check(Match(flat, "Melee", null) && Match(flat, "Travel", null) && !Match(flat, "ModSpear", spear), "Custom group members became recursive references");
        check(!HasRules(Rules(groups.Replace("pickup_blacklist: [Equipment]", "pickup_blacklist: [Empty]")).Black), "Empty custom blacklist group should not activate guards");
        check(Match(Rules(groups.Replace("[Travel]", "[' Travel ']")).White, "ModSpear", null), "Custom group whitespace handling failed");
        var wrongCase = Rules(groups.Replace("[Travel]", "[travel]")).White;
        check(!Match(wrongCase, "ModSpear", spear) && Match(wrongCase, "Travel", null), "Custom group case mismatch did not fall back to literal");
        var distinct = "item_prefab_policy: {groups: {Travel: [Wood], travel: [Iron]}, pickup_whitelist: [Travel], pickup_blacklist: [travel]}";
        var caseGroups = Rules(distinct);
        check(Match(caseGroups.White, "Wood", null) && !Match(caseGroups.White, "Iron", null), "Uppercase custom group merged with lowercase definition");
        check(Match(caseGroups.Black, "Iron", null) && !Match(caseGroups.Black, "Wood", null), "Lowercase custom group lost during synchronization");
        foreach (var order in new[] { "Travel, travel", "travel, Travel" })
        {
            var both = Rules(distinct.Replace("pickup_whitelist: [Travel]", "pickup_whitelist: [" + order + "]")).White;
            check(Match(both, "Wood", null) && Match(both, "Iron", null), "Selector deduplication ignored custom group case/order");
        }
        var shadow = Rules("item_prefab_policy: {groups: {Bow: [Iron]}, pickup_whitelist: [Bow]}").White;
        check(Match(shadow, "Iron", null) && !Match(shadow, "Bow", null), "Exact custom group did not take priority over prefab fallback");
        var afterReload = Rules(groups.Replace("[ModSpear, AxeStone]", "[Iron]"));
        check(!Match(afterReload.White, "ModSpear", spear) && Match(afterReload.White, "Iron", wood), "Group reload retained stale members");
        check(Match(custom.White, "ModSpear", spear), "Compiling new rules mutated previous rules");

        var melee = Select("Melee");
        var ranged = Select("Ranged");
        var magic = Select("Magic");
        var equipment = Select("Equipment");
        foreach (var (selector, skill) in new[] { ("sword", "Swords"), ("axe", "Axes"), ("club", "Clubs"),
                     ("knife", "Knives"), ("spear", "Spears"), ("polearm", "Polearms"), ("fists", "Unarmed") })
        {
            var weapon = Item("OneHandedWeapon", skill, attack: true, damage: 10);
            check(Match(Select(selector), "UnusualModName", weapon), "Subgroup missed mod weapon: " + selector);
            check(Match(melee, "UnusualModName", weapon) && !Match(equipment, "UnusualModName", weapon), "Weapon top-level groups wrong: " + selector);
        }
        check(!Match(melee, "Material", wood) && !Match(melee, "SpearBronze", null), "Melee inferred a weapon from default fields or prefab name");
        check(!Match(Select("spear"), "ModAxe", axe), "Spear subgroup includes axes");
        var live = Item("OneHandedWeapon", "Spears", attack: true, damage: 10);
        var spears = Select("spear");
        check(Match(spears, "LiveItem", live), "Initial live classification failed");
        Field(Shared(live), "m_skillType", "Axes");
        check(!Match(spears, "LiveItem", live), "Classification cached stale shared data");

        foreach (var (selector, item) in new[] {
                     ("shield", Item("Shield")), ("pickaxe", Item("TwoHandedWeapon", "Pickaxes")),
                     ("tool", Item("Tool")), ("tool", Item("Torch")), ("tool", Item("Tool", "Fishing")) })
        {
            check(Match(Select(selector), "ModItem", item) && Match(melee, "ModItem", item), "Melee tool/shield missing: " + selector);
        }
        foreach (var (selector, kind) in new[] { ("helmet", "Helmet"), ("chest", "Chest"), ("legs", "Legs"),
                     ("cape", "Shoulder"), ("utility", "Utility"), ("trinket", "Trinket") })
        {
            foreach (var item in new[] { Item(kind), Item("Misc", attach: kind) })
                check(Match(Select(selector), "ModArmor", item) && Match(equipment, "ModArmor", item), "Equipment type/attach missing: " + selector);
        }
        foreach (var (selector, item) in new[] {
                     ("bow", Item("Bow", "Bows", attack: true, damage: 10)),
                     ("crossbow", Item("Bow", "Crossbows", attack: true, damage: 10)),
                     ("arrow", Item("Ammo", ammo: "$ammo_arrows", damage: 10)),
                     ("bolt", Item("Ammo", ammo: "$ammo_bolts", damage: 10)),
                     ("ammo", Item("AmmoNonEquipable", ammo: "ModAmmo")),
                     ("bomb", Item("OneHandedWeapon", attack: true, damage: 10, animation: "Unarmed", bomb: true)) })
        {
            check(Match(Select(selector), "ModRanged", item) && Match(ranged, "ModRanged", item), "Ranged subgroup missing: " + selector);
            check(!Match(melee, "ModRanged", item), "Ranged item leaked into Melee: " + selector);
        }
        foreach (var ammoType in new[] { "$item_fishingbait", "mead", "ModSpell" })
        {
            var item = Item("Ammo", ammo: ammoType);
            check(!Match(ranged, "NonCombat", item) && Match(Select("ammo"), "NonCombat", item), "Ranged/ammo noncombat boundary changed");
        }
        foreach (var (selector, skill, damage) in new[] { ("elementalmagic", "ElementalMagic", 10f), ("bloodmagic", "BloodMagic", 0f) })
        {
            var item = Item("TwoHandedWeapon", skill, attack: true, damage: damage);
            check(Match(Select(selector), "ModStaff", item) && Match(magic, "ModStaff", item), "Magic subgroup missing: " + selector);
            check(!Match(melee, "ModStaff", item) && !Match(ranged, "ModStaff", item), "Magic staff leaked into physical groups");
        }

        foreach (var (literal, skill, kind) in new[] { ("Bow", "Bows", "Bow"), ("Club", "Clubs", "OneHandedWeapon") })
        {
            var item = Item(kind, skill, attack: true, damage: 10);
            check(Match(Select(literal), literal, item) && !Match(Select(literal), "Other" + literal, item), "Existing literal broadened: " + literal);
            var subgroup = literal.ToLowerInvariant();
            check(Match(Select(subgroup), "Other" + literal, item), "Lowercase subgroup failed: " + subgroup);
            check(!Match(Select(literal.ToUpperInvariant()), "Other" + literal, item), "Case-mismatched group broadened prefab fallback: " + literal);
            foreach (var order in new[] { literal + ", " + subgroup, subgroup + ", " + literal })
            {
                var both = Rules("item_prefab_policy: {pickup_whitelist: [" + order + "], pickup_blacklist: [" + order + "]}");
                foreach (var rule in new[] { both.White, both.Black })
                    check(Match(rule, literal, null) && Match(rule, "Other" + literal, item), "Mixed prefab/group selector lost one case: " + order);
            }
        }
        check(Match(Select("melee"), "Melee", null) && !Match(Select("melee"), "ModSpear", spear), "Top-level group case mismatch did not select literal prefab");
        check(Match(Select(" Melee "), "ModSpear", spear), "Top-level group whitespace handling failed");
        foreach (var literal in new[] { "group:bow", "prefab:Bow" })
            check(Match(Select(literal), literal, null) && !Match(Select(literal), "Bow", Item("Bow")), "Removed prefix still has special meaning");
        foreach (var invalid in new[] {
                     "groups: {Melee: [Wood]}", "groups: {bow: [Wood]}", "groups: {A: [Wood], ' A ': [Iron]}", "groups: {'': [Wood]}",
                     "groups: {A: null}", "groups: {A: [null]}", "groups: {A: ['(Clone)']}",
                     "groups: {A: Wood}", "groups: {'A:B': [Wood]}",
                     "groups: {A: [Wood], A: [Iron]}", "pickup_whitelist: [null]" })
            Parse("item_prefab_policy: {" + invalid + "}", expected: false);
        Parse("item_prefab_policy: {groups: {" + string.Join(", ", Enumerable.Range(0, 129).Select(i => "G" + i + ": []")) + "}}", expected: false);
        Parse("item_prefab_policy: {groups: {A: [" + string.Join(", ", Enumerable.Repeat("Wood", 4097)) + "]}}", expected: false);
        Parse("item_prefab_policy: {groups: {A: ['" + new string('x', 257) + "']}}", expected: false);
    }
}
