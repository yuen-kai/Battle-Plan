using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

// Solo matches still need a server for IsServer logic but no socket; UnityTransport cannot listen in a browser.
// Netcode skips the host on ClientRpc fan-out and handles its ServerRpcs inline, so nothing is ever queued for the wire.
[DisallowMultipleComponent]
public sealed class OfflineTransport : NetworkTransport
{
    public override ulong ServerClientId => 0;

    // Routes networkManager through this transport for a solo match.
    public static void Configure(NetworkManager networkManager)
    {
        if (networkManager == null)
            throw new ArgumentNullException(nameof(networkManager));
        if (IsRunning(networkManager))
            throw new InvalidOperationException(
                "The transport cannot be changed while NGO is running."
            );

        if (!networkManager.TryGetComponent(out OfflineTransport transport))
            transport = networkManager.gameObject.AddComponent<OfflineTransport>();

        networkManager.NetworkConfig.NetworkTransport = transport;
    }

    // Routes networkManager back through UnityTransport for networked play.
    public static void Restore(NetworkManager networkManager)
    {
        if (networkManager == null || networkManager.NetworkConfig == null)
            return;
        if (!(networkManager.NetworkConfig.NetworkTransport is OfflineTransport))
            return;

        // Netcode caches the transport when it initialises, so swapping it mid-session would
        // leave the sender pointing at the old one. Cleanup paths call this unconditionally.
        if (IsRunning(networkManager))
            return;

        if (networkManager.TryGetComponent(out UnityTransport transport))
            networkManager.NetworkConfig.NetworkTransport = transport;
    }

    private static bool IsRunning(NetworkManager networkManager)
    {
        return networkManager.IsListening || networkManager.IsServer || networkManager.IsClient;
    }

    public override void Initialize(NetworkManager networkManager = null) { }

    public override bool StartServer() => true;

    public override bool StartClient()
    {
        Debug.LogError(
            "[OfflineTransport] A solo match has no host to connect to. "
                + "Restore UnityTransport before joining a networked match."
        );
        return false;
    }

    public override void Send(ulong clientId, ArraySegment<byte> payload, NetworkDelivery networkDelivery)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Reaching this means something addressed the host as though it were a remote peer,
        // and that message is now lost. Nothing in a solo match should get this far.
        Debug.LogWarning(
            $"[OfflineTransport] Dropped {payload.Count} bytes addressed to client {clientId}."
        );
#endif
    }

    public override NetworkEvent PollEvent(
        out ulong clientId,
        out ArraySegment<byte> payload,
        out float receiveTime
    )
    {
        clientId = ServerClientId;
        payload = default;
        receiveTime = Time.realtimeSinceStartup;
        return NetworkEvent.Nothing;
    }

    public override void DisconnectRemoteClient(ulong clientId) { }

    public override void DisconnectLocalClient() { }

    public override ulong GetCurrentRtt(ulong clientId) => 0;

    public override void Shutdown() { }
}
