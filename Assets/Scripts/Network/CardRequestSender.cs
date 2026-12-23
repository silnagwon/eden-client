using System;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Network.Protocol;

/// <summary>검증된 카드 및 턴 요청을 기존 네트워크 송신 경로로 전달합니다.</summary>
public sealed class CardRequestSender : ICardRequestSender
{
    private readonly Func<IRequest, Task> _sendPacket;

    public CardRequestSender(NetworkManager network)
    {
        if (network == null) throw new ArgumentNullException(nameof(network));
        _sendPacket = network.SendAsync;
    }

    public CardRequestSender(Func<IRequest, Task> sendPacket)
    {
        _sendPacket = sendPacket ?? throw new ArgumentNullException(nameof(sendPacket));
    }

    public async Task<CardSendResult> SendAsync(IRequest request, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return new CardSendResult(CardSendStatus.Canceled);
        if (request == null)
            return new CardSendResult(CardSendStatus.InvalidRequest);

        try
        {
            // 큐에 들어간 프레임은 취소 토큰으로 되돌릴 수 없습니다. 실제 쓰기 결과를 기다립니다.
            await _sendPacket(request);
            return new CardSendResult(CardSendStatus.Sent);
        }
        catch (OperationCanceledException)
        {
            return new CardSendResult(CardSendStatus.Canceled);
        }
        catch (Exception error)
        {
            return new CardSendResult(CardSendStatus.Failed, error);
        }
    }
}
