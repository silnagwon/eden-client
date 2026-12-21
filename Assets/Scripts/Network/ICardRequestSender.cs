using System;
using System.Threading;
using System.Threading.Tasks;

/// <summary>클라이언트 전송 상태입니다. Sent도 서버의 카드 사용 승인을 뜻하지 않습니다.</summary>
public enum CardSendStatus
{
    Failed,
    Sent,
    Canceled,
    InvalidRequest,
    NotConfigured
}

public readonly struct CardSendResult
{
    public CardSendStatus Status { get; }
    public Exception Error { get; }

    public CardSendResult(CardSendStatus status, Exception error = null)
    {
        Status = status;
        Error = error;
    }
}

public interface ICardRequestSender
{
    /// <summary>완료된 선택과 사용 카드의 원래 ID를 전달합니다. 방어에만 선택 당시의 상황이 필요합니다.</summary>
    Task<CardSendResult> SendAsync(
        CardSelectionResult selection,
        uint expectedCardInstanceId,
        DefenseCard.Timing? defenseTiming = null,
        CancellationToken cancellationToken = default);
}
