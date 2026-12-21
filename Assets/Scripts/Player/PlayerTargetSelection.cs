using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>외부에서 허용한 후보를 현재 참가자와 대조하고, 대상 선택이 끝날 때까지 유효성을 확인한다.</summary>
public static class PlayerTargetSelection
{
    public sealed class InvalidatedException : InvalidOperationException
    {
        public InvalidatedException() : base("선택 가능한 대상이 변경되었습니다. 다시 선택하세요.") { }
    }

    public static async Task<CardSelectionResult> SelectAsync(
        Card card, PlayerRegistry players, IReadOnlyList<uint> allowedIds,
        CancellationToken cancellationToken, LootCard.OptionsProvider lootProvider = null,
        Func<uint, bool> stillAllowed = null)
    {
        await Awaitable.MainThreadAsync();
        cancellationToken.ThrowIfCancellationRequested();
        if (card == null)
            throw new ArgumentNullException(nameof(card));
        if (allowedIds == null)
            throw new ArgumentNullException(nameof(allowedIds));
        if (players == null || !players.TryGetLocalPlayer(out var user) || !user.isActiveAndEnabled)
            throw new InvalidOperationException("활성 로컬 플레이어를 등록하세요.");

        // 버튼 순서는 제공된 후보 순서를 유지한다. 약탈의 본인 포함 여부는 제공자가 결정한다.
        var ids = new List<uint>();
        var candidates = new Dictionary<uint, PlayerInfo>();
        foreach (uint id in allowedIds)
        {
            if (!players.TryGetPlayer(id, out var player) || !player.IsTargetable)
                continue;
            if (player == user && (card is AttackCard || card is HealCard))
                continue;
            if (candidates.TryAdd(id, player))
                ids.Add(player.PlayerId);
        }
        if (ids.Count == 0)
            throw new InvalidOperationException("선택할 수 있는 플레이어가 없습니다.");

        using var selection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bool invalidated = false;
        uint? lootPlayer = null;
        LootCardOptions options = null;

        bool IsCurrent(uint id) =>
            players != null && players.TryGetPlayer(id, out var current) && current.IsTargetable &&
            candidates.TryGetValue(id, out var original) && current == original;

        void OnPlayerChanged(uint id)
        {
            // 약탈의 두 번째 단계에서는 이미 선택한 한 명만 추적한다.
            bool relevant = lootPlayer.HasValue ? id == lootPlayer.Value : candidates.ContainsKey(id);
            if (user == null || !user.IsLocalPlayer || !user.isActiveAndEnabled || (relevant && !IsCurrent(id)))
            {
                invalidated = true;
                selection.Cancel();
            }
        }

        async Task<LootCardOptions> LoadOptions(uint id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (stillAllowed?.Invoke(id) == false || !IsCurrent(id))
                throw new InvalidatedException();

            token.ThrowIfCancellationRequested();
            lootPlayer = id;
            options = await lootProvider(id, token);
            return options;
        }

        switch (card)
        {
            case AttackCard attack:
                attack.SetTargets(ids);
                break;
            case HealCard heal:
                heal.SetTargets(ids, user.PlayerId);
                break;
            case LootCard loot:
                if (lootProvider == null)
                    throw new ArgumentNullException(nameof(lootProvider));
                loot.SetTargets(ids, LoadOptions);
                break;
            default:
                throw new ArgumentException("플레이어 대상 선택을 지원하지 않는 카드입니다.", nameof(card));
        }

        players.PlayerChanged += OnPlayerChanged;
        try
        {
            var result = await card.SelectAsync(selection.Token);
            cancellationToken.ThrowIfCancellationRequested();
            if (!result.TargetPlayerId.HasValue || stillAllowed?.Invoke(result.TargetPlayerId.Value) == false ||
                invalidated || !IsCurrent(result.TargetPlayerId.Value))
                throw new InvalidatedException();
            if (card is LootCard && (options == null || options.Invalidated.IsCancellationRequested ||
                options.PlayerId != result.TargetPlayerId || !result.TargetCardInstanceId.HasValue ||
                !options.CardIds.Contains(result.TargetCardInstanceId.Value)))
                throw new InvalidatedException();

            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested &&
            (invalidated || options?.Invalidated.IsCancellationRequested == true))
        {
            throw new InvalidatedException();
        }
        finally
        {
            players.PlayerChanged -= OnPlayerChanged;
        }
    }
}
