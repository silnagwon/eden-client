using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class LootCard : Card
{
    public delegate Task<LootCardOptions> OptionsProvider(uint playerId, CancellationToken cancellationToken);

    private LootSelectionUI _selectionUI;
    private uint[] _targets;
    private OptionsProvider _provider;

    public override CardType CardType => CardType.Loot;

    internal void BindSelectionUI(LootSelectionUI selectionUI)
    {
        _selectionUI = selectionUI;
    }

    /// <summary>외부에서 정한 플레이어 후보와 이번 선택에 사용할 조회 함수를 지정합니다.</summary>
    public void SetTargets(IReadOnlyList<uint> playerIds, OptionsProvider provider)
    {
        if (IsSelecting)
            throw new InvalidOperationException("선택 중에는 약탈 대상을 변경할 수 없습니다.");

        ClearPendingSelection();
        if (playerIds == null)
            throw new ArgumentNullException(nameof(playerIds));
        if (provider == null)
            throw new ArgumentNullException(nameof(provider));

        var targets = new uint[playerIds.Count];
        for (int i = 0; i < targets.Length; i++)
            targets[i] = playerIds[i];
        _targets = targets;
        _provider = provider;
    }

    protected override void ClearPendingSelection()
    {
        _targets = null;
        _provider = null;
    }

    protected override async Task<CardSelectionResult> SelectCoreAsync(CancellationToken cancellationToken)
    {
        await Awaitable.MainThreadAsync();
        var targets = _targets;
        var provider = _provider;
        ClearPendingSelection();
        cancellationToken.ThrowIfCancellationRequested();
        if (this == null || !isActiveAndEnabled)
            throw new OperationCanceledException();
        if (_selectionUI == null)
            throw new InvalidOperationException("약탈 선택 UI가 연결되지 않았습니다.");
        if (targets == null || targets.Length == 0 || provider == null)
            throw new InvalidOperationException("약탈 선택 전에 SetTargets로 플레이어 후보와 조회 함수를 지정하세요.");

        try
        {
            uint playerId = await SelectPlayerAsync(targets, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _selectionUI.ShowLoading();
            var options = await LoadOptionsAsync(provider, playerId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (options == null || options.PlayerId != playerId)
                throw new InvalidOperationException("선택한 플레이어의 약탈 대상 정보가 유효하지 않습니다.");
            if (options.CardIds.Count == 0)
                throw new InvalidOperationException("선택 가능한 약탈 대상 카드가 없습니다.");

            using var current = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, options.Invalidated);
            uint targetId = await SelectTargetCardAsync(options.CardIds, current.Token);
            current.Token.ThrowIfCancellationRequested();
            return new CardSelectionResult(CardType, CardInstanceId, playerId, targetId);
        }
        finally
        {
            if (_selectionUI != null)
                _selectionUI.Hide(this);
        }
    }

    private async Task<uint> SelectPlayerAsync(IReadOnlyList<uint> playerIds, CancellationToken token)
    {
        var selector = _selectionUI.ShowPlayers(this);
        return await selector.SelectAsync(playerIds, token);
    }

    private async Task<uint> SelectTargetCardAsync(IReadOnlyList<uint> cardIds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var selector = _selectionUI.ShowCards();
        return await selector.SelectAsync(cardIds, token);
    }

    private static async Task<LootCardOptions> LoadOptionsAsync(OptionsProvider provider, uint playerId,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var request = provider(playerId, token)
            ?? throw new InvalidOperationException("약탈 대상 조회 작업이 없습니다.");
        if (!request.IsCompleted)
        {
            // 제공자가 취소에 늦게 응답해도 화면을 닫고, 이전 요청을 다음 선택과 분리합니다.
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = token.Register(() => cancelled.TrySetResult(true));
            if (await Task.WhenAny(request, cancelled.Task) != request)
            {
                _ = request.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                throw new OperationCanceledException(token);
            }
        }

        return await request;
    }
}
