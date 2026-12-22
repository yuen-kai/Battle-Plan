using System;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;

public enum ReconnectTransportMode : byte
{
    None,
    Direct,
    Relay,
}

// A locally generated token sent as the NGO approval payload, not the UGS player ID, since direct and
// loopback matches never sign in.
public static class ReconnectSession
{
    // Guid.ToString("N").
    public const int TokenLength = 32;

    // Read from an unauthenticated peer, so length-capped before decoding.
    private const int MaximumPayloadBytes = 64;
    private const string TokenPrefsKeyPrefix = "BattlePlan.ReconnectToken.";

    private static string localToken;
    private static ReconnectTransportMode transportMode = ReconnectTransportMode.None;
    private static string relayJoinCode;

    public static ReconnectTransportMode TransportMode => transportMode;

    public static bool CanAttemptRejoin =>
        transportMode != ReconnectTransportMode.None && IsValidToken(LocalToken);

    // MPPM virtual players share PlayerPrefs, so the key includes the launch profile or a host and its clone race for one seat.
    public static string LocalToken
    {
        get
        {
            if (IsValidToken(localToken))
                return localToken;

            string key =
                TokenPrefsKeyPrefix
                + RelayManager.BuildAuthenticationProfile(Environment.GetCommandLineArgs());
            string stored = PlayerPrefs.GetString(key, string.Empty);
            if (!IsValidToken(stored))
            {
                stored = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(key, stored);
                PlayerPrefs.Save();
            }

            localToken = stored;
            return localToken;
        }
    }

    public static bool IsValidToken(string token)
    {
        if (token == null || token.Length != TokenLength)
            return false;

        foreach (char character in token)
        {
            bool isHex =
                (character >= '0' && character <= '9') || (character >= 'a' && character <= 'f');
            if (!isHex)
                return false;
        }

        return true;
    }

    public static byte[] EncodePayload(string token)
    {
        return IsValidToken(token) ? Encoding.ASCII.GetBytes(token) : Array.Empty<byte>();
    }

    public static string DecodeToken(byte[] payload)
    {
        if (payload == null || payload.Length != TokenLength || payload.Length > MaximumPayloadBytes)
            return null;

        string token = Encoding.ASCII.GetString(payload);
        return IsValidToken(token) ? token : null;
    }

    public static void ApplyConnectionPayload(NetworkManager networkManager)
    {
        if (networkManager == null || networkManager.NetworkConfig == null)
            return;

        networkManager.NetworkConfig.ConnectionData = EncodePayload(LocalToken);
    }

    public static void RememberDirectClient()
    {
        transportMode = ReconnectTransportMode.Direct;
        relayJoinCode = null;
    }

    public static void RememberRelayClient(string joinCode)
    {
        if (!RelayManager.TryNormalizeJoinCode(joinCode, out string normalized))
        {
            Clear();
            return;
        }

        transportMode = ReconnectTransportMode.Relay;
        relayJoinCode = normalized;
    }

    // Called whenever this client leaves a match on purpose.
    public static void Clear()
    {
        transportMode = ReconnectTransportMode.None;
        relayJoinCode = null;
    }

    // Relay must re-enter the allocation because the client's binding went down with the connection.
    public static Task PrepareTransportAsync()
    {
        return transportMode == ReconnectTransportMode.Relay
            ? PrepareRelayTransportAsync(relayJoinCode)
            : Task.CompletedTask;
    }

    private static async Task PrepareRelayTransportAsync(string joinCode)
    {
        RelayManager relayManager = RelayManager.Instance;
        GameObject temporaryHost = null;

        // RelayManager lives in JoinGame, so a rejoin from the Game scene stands one up for the call.
        if (relayManager == null)
        {
            temporaryHost = new GameObject("ReconnectRelayManager");
            UnityEngine.Object.DontDestroyOnLoad(temporaryHost);
            relayManager = temporaryHost.AddComponent<RelayManager>();
        }

        try
        {
            await relayManager.PrepareClientAsync(joinCode);
        }
        finally
        {
            if (temporaryHost != null)
                UnityEngine.Object.Destroy(temporaryHost);
        }
    }
}
