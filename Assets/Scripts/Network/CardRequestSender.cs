using System;
using System.Threading;
using System.Threading.Tasks;

public sealed class CardRequestSender : ICardRequestSender
{
    // 공유 패킷 확정 후 이 함수에서 종류와 상황에 맞게 변환하고 공통 전송 함수를 호출합니다.
    // 두 인자는 클라이언트 데이터이며 그대로 직렬화하거나 서버 식별값으로 사용하지 않습니다.
    public delegate Task<bool> SendPacketAsync(
        CardSelectionResult selection, DefenseCard.Timing? defenseTiming, CancellationToken cancellationToken);

    private readonly SendPacketAsync _sendPacket;

    public CardRequestSender(SendPacketAsync sendPacket = null)
    {
        _sendPacket = sendPacket;
    }

    public async Task<CardSendResult> SendAsync(
        CardSelectionResult selection,
        uint expectedCardInstanceId,
        DefenseCard.Timing? defenseTiming = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return new CardSendResult(CardSendStatus.Canceled);
        if (selection == null || selection.CardInstanceId != expectedCardInstanceId ||
            !HasValidTargets(selection, defenseTiming))
            return new CardSendResult(CardSendStatus.InvalidRequest);
        if (_sendPacket == null)
            return new CardSendResult(CardSendStatus.NotConfigured);

        try
        {
            bool sent = await _sendPacket(selection, defenseTiming, cancellationToken);
            // 전송이 완료된 뒤의 취소로 이미 보낸 요청의 결과를 바꾸지 않습니다.
            return new CardSendResult(sent ? CardSendStatus.Sent : CardSendStatus.Failed);
        }
        catch (OperationCanceledException)
        {
            return new CardSendResult(CardSendStatus.Canceled);
        }
        catch (Exception exception)
        {
            return new CardSendResult(CardSendStatus.Failed, exception);
        }
    }

    private static bool HasValidTargets(CardSelectionResult selection, DefenseCard.Timing? defenseTiming)
    {
        if (selection.CardType != CardType.Defense && defenseTiming.HasValue)
            return false;

        // ID 0도 유효합니다. 후보 자격이나 실제 카드 소유 여부는 검사하지 않습니다.
        bool player = selection.TargetPlayerId.HasValue;
        bool card = selection.TargetCardInstanceId.HasValue;
        switch (selection.CardType)
        {
            case CardType.Attack:
            case CardType.Heal:
                return player && !card;
            case CardType.Supply:
                return !player && !card;
            case CardType.Defense:
                return !player && !card &&
                       (defenseTiming == DefenseCard.Timing.MorningReaction ||
                        defenseTiming == DefenseCard.Timing.NightSubmission);
            case CardType.Loot:
                return player && card;
            default:
                return false;
        }
    }
}
