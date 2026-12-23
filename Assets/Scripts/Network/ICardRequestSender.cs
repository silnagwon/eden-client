using System;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;

/// <summary>클라이언트 전송 상태입니다. Sent도 서버의 카드 사용 승인을 뜻하지 않습니다.</summary>
public enum CardSendStatus
{
    Failed,
    Sent,
    Canceled,
    InvalidRequest,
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
    /// <summary>취소 토큰은 요청을 큐에 넣기 전에 확인합니다.</summary>
    Task<CardSendResult> SendAsync(IRequest request, CancellationToken cancellationToken = default);
}
