using System;

namespace STUWard;

internal readonly struct ManagedWardProjection
{
    internal ManagedWardProjection(string accountId, bool hasResolvedGroup, WardGroupIdentity group)
    {
        AccountId = accountId ?? string.Empty;
        HasResolvedGroup = hasResolvedGroup;
        Group = group;
    }

    internal string AccountId { get; }
    internal bool HasResolvedGroup { get; }
    internal WardGroupIdentity Group { get; }
}

internal static class ManagedWardProjectionService
{
    internal static ManagedWardProjection ResolveProjection(ZDO? zdo, long ownerPlayerId, string wardSteamAccountId)
    {
        if (zdo == null)
        {
            return default;
        }

        var canonicalOwnerAccountId = ownerPlayerId != 0L ? WardOwnership.GetPlayerAccountId(ownerPlayerId) : string.Empty;
        var normalizedAccountId = !string.IsNullOrWhiteSpace(canonicalOwnerAccountId)
            ? WardOwnership.NormalizeAccountIdValue(canonicalOwnerAccountId)
            : WardOwnership.ResolveWardSteamAccountId(zdo, ownerPlayerId, wardSteamAccountId);
        if (string.IsNullOrWhiteSpace(normalizedAccountId))
        {
            return new ManagedWardProjection(string.Empty, hasResolvedGroup: false, default);
        }

        var ownerName = GuildsCompat.GetWardOwnerNameForProjection(zdo);
        if (WardGroupCompat.TryResolveProjectedGroupIdentity(ownerPlayerId, normalizedAccountId, ownerName, out var group))
        {
            return new ManagedWardProjection(normalizedAccountId, hasResolvedGroup: true, group);
        }

        return new ManagedWardProjection(normalizedAccountId, hasResolvedGroup: false, default);
    }

    internal static ManagedWardProjection ResolveExplicitProjection(
        long ownerPlayerId,
        string wardSteamAccountId,
        WardGroupIdentity group)
    {
        var canonicalOwnerAccountId = ownerPlayerId != 0L
            ? WardOwnership.GetPlayerAccountId(ownerPlayerId)
            : string.Empty;
        var normalizedAccountId = !string.IsNullOrWhiteSpace(canonicalOwnerAccountId)
            ? WardOwnership.NormalizeAccountIdValue(canonicalOwnerAccountId)
            : WardOwnership.NormalizeAccountIdValue(wardSteamAccountId);
        return new ManagedWardProjection(normalizedAccountId, hasResolvedGroup: true, group);
    }

    private static bool RefreshProjection(ZDO? zdo, long ownerPlayerId, string wardSteamAccountId)
    {
        return ApplyProjection(zdo, ResolveProjection(zdo, ownerPlayerId, wardSteamAccountId));
    }

    internal static bool ApplyProjection(
        ZDO? zdo,
        ManagedWardProjection projection,
        bool requireServer = true)
    {
        if (zdo == null || (requireServer && (ZNet.instance == null || !ZNet.instance.IsServer())))
        {
            return false;
        }

        var accountChanged = false;
        if (!string.IsNullOrWhiteSpace(projection.AccountId) &&
            !string.Equals(WardOwnership.GetWardSteamAccountId(zdo), projection.AccountId, StringComparison.Ordinal))
        {
            zdo.Set(WardOwnership.SteamAccountIdKey, projection.AccountId);
            accountChanged = true;
        }

        var groupChanged = false;
        if (projection.HasResolvedGroup)
        {
            groupChanged = WardGroupCompat.ApplyProjectedGroupMetadata(zdo, projection.Group);
        }

        return accountChanged || groupChanged;
    }

    internal static void ObserveAuthoritativeWard(
        ZDO? zdo,
        long ownerPlayerId,
        string wardSteamAccountId,
        bool authoritativeMetadataChanged,
        bool liveDisplayRefresh = false)
    {
        var changed = RefreshProjection(zdo, ownerPlayerId, wardSteamAccountId);
        UpdateRegistry(zdo, forceSend: authoritativeMetadataChanged || changed);
        ManagedWardMapStateService.NotifyWardMutation(zdo, notifyPins: true, liveDisplayRefresh);
    }

    internal static void RefreshProjectedMetadata(
        ZDO? zdo,
        long ownerPlayerId,
        string wardSteamAccountId,
        bool forceSendWhenMetadataChanged = false,
        bool liveDisplayRefresh = false)
    {
        var changed = RefreshProjection(zdo, ownerPlayerId, wardSteamAccountId);
        UpdateRegistry(zdo, forceSend: changed && forceSendWhenMetadataChanged);
        if (changed)
            ManagedWardMapStateService.NotifyWardMutation(zdo, notifyPins: false, liveDisplayRefresh);
    }

    internal static bool ApplyOwnedLocalProjection(
        ZDO? zdo,
        ManagedWardProjection projection,
        bool forceSendWhenMetadataChanged = true,
        bool liveDisplayRefresh = false)
    {
        var changed = ApplyProjection(zdo, projection, requireServer: false);
        UpdateRegistry(zdo, forceSend: changed && forceSendWhenMetadataChanged);
        if (changed)
            ManagedWardMapStateService.NotifyWardMutation(zdo, notifyPins: true, liveDisplayRefresh);
        return changed;
    }

    private static void UpdateRegistry(ZDO? zdo, bool forceSend)
    {
        ManagedWardRegistry.UpsertEntry(zdo);

        if (zdo != null && zdo.IsValid() && forceSend)
        {
            ZDOMan.instance?.ForceSendZDO(zdo.m_uid);
        }
    }
}
