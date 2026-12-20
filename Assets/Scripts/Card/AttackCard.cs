using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class AttackCard : Card
{
    private AttackSelectionUI _selectionUI;
    private uint[] _targets;

    public override CardType CardType => CardType.Attack;

    internal void BindSelectionUI(AttackSelectionUI selectionUI)
    {
        _selectionUI = selectionUI;
    }

    /// <summary>호출자가 결정한 다음 선택의 후보를 복사합니다. ID 0도 유효합니다.</summary>
    public void SetTargets(IReadOnlyList<uint> playerIds)
    {
        if (IsSelecting)
            throw new InvalidOperationException("선택 중에는 대상을 변경할 수 없습니다.");

        _targets = null;
        if (playerIds == null)
            throw new ArgumentNullException(nameof(playerIds));

        var targets = new uint[playerIds.Count];
        for (int i = 0; i < targets.Length; i++)
            targets[i] = playerIds[i];
        _targets = targets;
    }

    protected override async Task<CardSelectionResult> SelectCoreAsync(CancellationToken cancellationToken)
    {
        await Awaitable.MainThreadAsync();
        var targets = _targets;
        _targets = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (this == null || !isActiveAndEnabled)
            throw new OperationCanceledException("비활성 카드의 선택이 취소되었습니다.");
        if (_selectionUI == null)
            throw new InvalidOperationException("씬의 공격 선택 UI가 연결되지 않았습니다.");
        if (targets == null || targets.Length == 0)
            throw new InvalidOperationException("공격 대상이 없습니다. 선택 전에 SetTargets를 호출하세요.");

        try
        {
            PlayerSelector selector = _selectionUI.Show(this);
            uint playerId = await selector.SelectAsync(targets, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new CardSelectionResult(CardType, CardInstanceId, targetPlayerId: playerId);
        }
        finally
        {
            if (_selectionUI != null)
                _selectionUI.Hide(this);
        }
    }
}
