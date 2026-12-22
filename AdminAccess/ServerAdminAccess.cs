using System;

namespace ValheimAdminAccess
{
    // Invoke on the server with the peer resolved from the actual request.
    internal static class ServerAdminAccess
    {
        internal static bool TryAuthorize(ZNet network, ZNetPeer peer, out string hostId) =>
            TryAuthorize(network, peer, out hostId, out _);

        internal static bool TryAuthorize(ZNet network, ZNetPeer peer, out string hostId, out string reason)
        {
            hostId = string.Empty;
            reason = "peer-not-ready";
            try
            {
                if (network == null || !ReferenceEquals(ZNet.instance, network) || !network.IsServer() ||
                    peer == null || !peer.IsReady() || !ReferenceEquals(network.GetPeer(peer.m_uid), peer) ||
                    peer.m_rpc == null || !peer.m_rpc.IsConnected() || peer.m_socket == null ||
                    !ReferenceEquals(peer.m_rpc.GetSocket(), peer.m_socket))
                    return false;

                hostId = peer.m_socket.GetHostName() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(hostId))
                {
                    reason = "host-id-unavailable";
                    return false;
                }

                // Respect the live server policy. Never retry a denial using aliases or cached IDs.
                bool allowed = network.IsAdmin(hostId);
                reason = allowed ? "approved" : "not-server-admin";
                return allowed;
            }
            catch (Exception error)
            {
                reason = "admin-check-error:" + error.GetType().Name;
                return false;
            }
        }
    }
}
