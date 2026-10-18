using System;
using System.Collections.Generic;
using System.Text;
using ServerSync;
using UnityEngine;
using YamlDotNet.Serialization;

namespace STUWard;

internal static class WardItemPrefabPolicy
{
    private static readonly CustomSyncedValue<string> ItemPrefabData = new(Plugin.ConfigSync, "itemPrefabData", string.Empty);

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithDuplicateKeyChecking()
        .Build();

    private static HashSet<string> _blockedItemPrefabNames = new(StringComparer.OrdinalIgnoreCase);
    private static WardPickupGroups.RuleSet _pickupWhitelist = new(null, new());
    private static WardPickupGroups.RuleSet _pickupBlacklist = new(null, new());

    private static bool _initialized;

    internal static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        ItemPrefabData.ValueChanged += ApplySyncedYaml;
        ManagedWardConfigFileService.ConfigChanged += HandleManagedWardConfigChanged;
        ApplyAuthoritativeConfigFromService();
    }

    internal static void Shutdown()
    {
        if (!_initialized)
        {
            return;
        }

        ItemPrefabData.ValueChanged -= ApplySyncedYaml;
        ManagedWardConfigFileService.ConfigChanged -= HandleManagedWardConfigChanged;
        _initialized = false;
    }

    internal static bool IsBlockedItem(string prefabName)
    {
        prefabName = NormalizePrefabName(prefabName);
        return !string.IsNullOrWhiteSpace(prefabName) && _blockedItemPrefabNames.Contains(prefabName);
    }

    internal static bool IsBlockedItem(ItemDrop.ItemData? item)
    {
        return IsBlockedItem(GetItemPrefabName(item));
    }

    internal static bool HasBlockedItems()
    {
        return _blockedItemPrefabNames.Count > 0;
    }

    internal static bool CanAnyPickupBeBlocked()
    {
        return Plugin.PickupBlockMode.Value switch
        {
            Plugin.PickupBlockRule.AllowAllExceptBlacklist => _pickupBlacklist.HasRules,
            _ => true
        };
    }

    internal static bool ShouldBlockPickup(ItemDrop? itemDrop)
    {
        var prefabName = GetItemPrefabName(itemDrop);
        return ShouldBlockPickup(prefabName, itemDrop?.m_itemData);
    }

    internal static bool ShouldBlockPickup(GameObject? go)
    {
        var itemDrop = go != null ? go.GetComponent<ItemDrop>() ?? go.GetComponentInParent<ItemDrop>() : null;
        var prefabName = GetItemPrefabName(itemDrop);
        if (string.IsNullOrWhiteSpace(prefabName) && go != null) prefabName = NormalizePrefabName(go.name);
        return ShouldBlockPickup(prefabName, itemDrop?.m_itemData);
    }

    internal static string GetItemPrefabName(ItemDrop.ItemData? item)
    {
        if (item == null)
        {
            return string.Empty;
        }

        return NormalizePrefabName(item.m_dropPrefab != null ? item.m_dropPrefab.name : string.Empty);
    }

    private static bool ShouldBlockPickup(string prefabName, ItemDrop.ItemData? item)
    {
        prefabName = NormalizePrefabName(prefabName);

        return Plugin.PickupBlockMode.Value switch
        {
            Plugin.PickupBlockRule.AllowAllExceptBlacklist => !string.IsNullOrWhiteSpace(prefabName) &&
                                                               _pickupBlacklist.Matches(prefabName, item),
            _ => string.IsNullOrWhiteSpace(prefabName) || !_pickupWhitelist.Matches(prefabName, item)
        };
    }

    private static string GetItemPrefabName(ItemDrop? itemDrop)
    {
        if (itemDrop == null)
        {
            return string.Empty;
        }

        var prefabName = GetItemPrefabName(itemDrop.m_itemData);
        return !string.IsNullOrWhiteSpace(prefabName)
            ? prefabName
            : NormalizePrefabName(itemDrop.name);
    }

    internal static string NormalizePrefabName(string prefabName) => WardPickupGroups.NormalizePrefabName(prefabName);

    private static void HandleManagedWardConfigChanged()
    {
        ApplyAuthoritativeConfigFromService();
    }

    private static void ApplyAuthoritativeConfigFromService()
    {
        if (!_initialized || !Plugin.ConfigSync.IsSourceOfTruth)
        {
            return;
        }

        ItemPrefabData.AssignLocalValue(ManagedWardConfigFileService.CurrentSnapshot.ItemPrefabPolicyYaml);
    }

    private static void ApplySyncedYaml()
    {
        if (!TryParseYaml(
                ItemPrefabData.Value,
                out var blockedItemPrefabNames,
                out var pickupWhitelist,
                out var pickupBlacklist))
        {
            return;
        }

        _blockedItemPrefabNames = blockedItemPrefabNames;
        _pickupWhitelist = pickupWhitelist;
        _pickupBlacklist = pickupBlacklist;
        Plugin.Log.LogInfo(
            $"Applied item prefab policy: blocked_item_prefabs={_blockedItemPrefabNames.Count}, pickup_whitelist_rules={_pickupWhitelist.HasRules}, pickup_blacklist_rules={_pickupBlacklist.HasRules}");
    }

    private static bool TryParseYaml(
        string yaml,
        out HashSet<string> blockedItemPrefabNames,
        out WardPickupGroups.RuleSet pickupWhitelist,
        out WardPickupGroups.RuleSet pickupBlacklist)
    {
        blockedItemPrefabNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        pickupWhitelist = new WardPickupGroups.RuleSet(null, new());
        pickupBlacklist = new WardPickupGroups.RuleSet(null, new());
        yaml ??= string.Empty;

        try
        {
            if (Encoding.UTF8.GetByteCount(yaml) > ManagedWardConfigFileService.MaxItemPolicyYamlBytes)
            {
                throw new FormatException(
                    $"The synchronized item prefab policy exceeds {ManagedWardConfigFileService.MaxItemPolicyYamlBytes} bytes.");
            }

            var data = string.IsNullOrWhiteSpace(yaml)
                ? new ManagedWardConfigFileService.ManagedWardItemPrefabPolicyYaml()
                : Deserializer.Deserialize<ManagedWardConfigFileService.ManagedWardItemPrefabPolicyYaml>(yaml) ??
                  new ManagedWardConfigFileService.ManagedWardItemPrefabPolicyYaml();

            ManagedWardConfigFileService.ValidateItemPrefabPolicy(data, out pickupWhitelist, out pickupBlacklist);
            AddEntries(blockedItemPrefabNames, data.BlockedItemPrefabs);
            return true;
        }
        catch (Exception exception)
        {
            Plugin.Log.LogWarning($"Failed to parse item prefab policy YAML '{ManagedWardConfigFileService.ConfigFileName}:item_prefab_policy': {exception.Message}");
            return false;
        }
    }

    private static void AddEntries(HashSet<string> result, IEnumerable<string>? prefabNames)
    {
        if (prefabNames == null)
        {
            return;
        }

        foreach (var prefabName in prefabNames)
        {
            var normalized = NormalizePrefabName(prefabName);
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                result.Add(normalized);
            }
        }
    }

}
