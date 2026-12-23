using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public sealed class DefenseCard : Card
{
    // 외부에서 알려 주는 이번 선택의 상황입니다. 서버 패킷 값이 아닙니다.
    public enum Timing
    {
        MorningReaction,
        NightSubmission
    }

    private DefenseSelectionUI _selectionUI;
    private Timing? _timing;

    public override CardType CardType => CardType.Defense;

    internal void BindSelectionUI(DefenseSelectionUI selectionUI)
    {
        _selectionUI = selectionUI;
    }

    public void SetTiming(Timing timing)
    {
        if (IsSelecting)
            throw new InvalidOperationException("선택 중에는 방어 상황을 변경할 수 없습니다.");

        _timing = null;
        if (timing != Timing.MorningReaction && timing != Timing.NightSubmission)
            throw new ArgumentOutOfRangeException(nameof(timing));

        _timing = timing;
    }

    protected override async Task<CardSelectionResult> SelectCoreAsync(CancellationToken cancellationToken)
    {
        await Awaitable.MainThreadAsync();
        var timing = _timing;
        _timing = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (this == null || !isActiveAndEnabled)
            throw new OperationCanceledException("비활성 카드의 선택이 취소되었습니다.");
        if (!timing.HasValue)
            throw new InvalidOperationException("방어 선택 전에 SetTiming으로 아침 반응 또는 밤 제출을 지정하세요.");

        if (timing == Timing.MorningReaction)
        {
            if (_selectionUI == null)
                throw new InvalidOperationException("아침 방어에 필요한 방어 선택 UI가 연결되지 않았습니다.");

            try
            {
                bool confirmed = await _selectionUI.ShowAsync(this, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                return new CardSelectionResult(CardType, CardInstanceId, useDefense: confirmed);
            }
            finally
            {
                if (_selectionUI != null)
                    _selectionUI.Hide(this);
            }
        }

        // 밤에는 카드 제출 외에 반응 결정을 받지 않는다.
        return new CardSelectionResult(CardType, CardInstanceId);
    }
}
