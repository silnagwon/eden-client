using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>한 게임의 참가자와 로컬 ID를 관리한다. 플레이어 오브젝트의 생성과 파괴는 호출자가 담당한다.</summary>
public sealed class PlayerRegistry : MonoBehaviour
{
    private readonly Dictionary<uint, PlayerInfo> _players = new();

    public uint? LocalPlayerId { get; private set; }
    public event Action<uint> PlayerChanged;

    public bool TryRegister(PlayerInfo player, bool isLocal = false)
    {
        if (player == null || !player.IsInitialized || !player.HasPlayerId ||
            player.Registry != null || (isLocal && LocalPlayerId.HasValue))
            return false;

        uint id = player.PlayerId;
        if (!_players.TryAdd(id, player))
            return false;

        player.Registry = this;
        if (isLocal)
            LocalPlayerId = id;
        PlayerChanged?.Invoke(id);
        return true;
    }

    public bool TrySetLocal(uint id)
    {
        if (LocalPlayerId.HasValue || !TryGetPlayer(id, out _))
            return false;

        LocalPlayerId = id;
        PlayerChanged?.Invoke(id);
        return true;
    }

    public bool TryGetPlayer(uint id, out PlayerInfo player)
    {
        if (_players.TryGetValue(id, out player) && player != null && player.IsInitialized)
            return true;

        player = null;
        return false;
    }

    public bool TryGetLocalPlayer(out PlayerInfo player)
    {
        player = null;
        return LocalPlayerId.HasValue && TryGetPlayer(LocalPlayerId.Value, out player);
    }

    public IReadOnlyList<PlayerInfo> GetPlayers() => new List<PlayerInfo>(_players.Values);
    public IReadOnlyList<uint> GetPlayerIds() => new List<uint>(_players.Keys);

    public bool Unregister(uint id)
    {
        if (!_players.Remove(id, out var player))
            return false;

        if (LocalPlayerId == id)
            LocalPlayerId = null;
        if (player != null)
            player.Registry = null;
        PlayerChanged?.Invoke(id);
        return true;
    }

    internal void NotifyStateChanged(PlayerInfo player)
    {
        if (player.Registry == this)
            PlayerChanged?.Invoke(player.PlayerId);
    }

    public void Clear()
    {
        foreach (uint id in GetPlayerIds())
            Unregister(id);
    }

    private void OnDestroy()
    {
        Clear();
        PlayerChanged = null;
    }
}
