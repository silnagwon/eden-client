using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public abstract class Card : MonoBehaviour
{
    private CancellationTokenSource _selectionCancellation;

    public abstract CardType CardType { get; }
    public uint CardInstanceId { get; private set; }
    public bool IsInitialized { get; private set; }
    public bool IsSelecting => _selectionCancellation != null;

    public void Initialize(uint cardInstanceId)
    {
        if (IsInitialized)
            throw new InvalidOperationException("이미 초기화된 카드입니다.");

        CardInstanceId = cardInstanceId;
        IsInitialized = true;
    }

    /// <summary>선택이 완료되면 결과를 반환하고, 취소되면 OperationCanceledException을 전달합니다.</summary>
    public async Task<CardSelectionResult> SelectAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || !IsInitialized)
        {
            // 자식 선택 함수에 진입하지 못한 요청도 미리 전달받은 입력을 남기지 않습니다.
            if (!IsSelecting)
                ClearPendingSelection();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("카드 선택 전에 Initialize를 호출해야 합니다.");
        }

        if (IsSelecting)
            throw new InvalidOperationException("이미 선택이 진행 중인 카드입니다.");

        using var selection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _selectionCancellation = selection;
        try
        {
            var result = await SelectCoreAsync(selection.Token);
            selection.Token.ThrowIfCancellationRequested();

            if (result == null || result.CardType != CardType || result.CardInstanceId != CardInstanceId)
                throw new InvalidOperationException("선택 결과가 현재 카드와 일치하지 않습니다.");

            return result;
        }
        finally
        {
            _selectionCancellation = null;
        }
    }

    /// <summary>자식 카드는 입력 대기에도 전달받은 취소 토큰을 사용합니다.</summary>
    protected abstract Task<CardSelectionResult> SelectCoreAsync(CancellationToken cancellationToken);

    public void CancelSelection()
    {
        _selectionCancellation?.Cancel();
    }

    protected virtual void ClearPendingSelection() { }

    protected virtual void OnDisable()
    {
        ClearPendingSelection();
        CancelSelection();
    }
}
