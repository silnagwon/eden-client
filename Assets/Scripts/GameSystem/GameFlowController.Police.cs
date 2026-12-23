using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Network.Protocol;

namespace Eden.Game
{
    /// <summary>경찰은 밤에 카드를 내는 대신 손패 한 장을 버리고 한 명을 조사할 수 있다.</summary>
    public sealed partial class GameFlowController
    {
        public bool IsInvestigating => _investigating;

        public bool CanStartInvestigation => State.Job == PlayerJob.POLICE && State.Hand.Count > 0 && CanSubmitNight;

        /// <summary>조사에 쓸 카드를 고르는 상태로 바꾸거나 되돌린다. 그동안 고른 카드는 해제된다.</summary>
        public void SetInvestigating(bool investigating)
        {
            _handler.RequireMainThread();
            if (_investigating == investigating || (investigating && !CanStartInvestigation)) return;
            _investigating = investigating;
            RefreshCardWindow();
        }

        /// <summary>서 있는 다른 플레이어만 조사할 수 있다.</summary>
        public bool CanInvestigate(uint targetPlayerId) => targetPlayerId != State.LocalPlayerId &&
            State.PlayerIds.Contains(targetPlayerId) && !State.IsFainted(targetPlayerId);

        /// <summary>고른 카드를 버리고 조사를 요청한다. 결과는 PoliceResults로 돌아온다.</summary>
        public async Task<CardSendResult> TrySendInvestigationAsync(uint targetPlayerId, CancellationToken token = default)
        {
            _handler.RequireMainThread();
            if (token.IsCancellationRequested) return new CardSendResult(CardSendStatus.Canceled);
            if (State.Job != PlayerJob.POLICE || !CanInvestigate(targetPlayerId) || _cards == null ||
                !_cards.TryGetSubmission(PlayerCardAction.SelectionMode.Investigate, out var cards) ||
                !TryBeginNightCardSubmission(out ulong ticket))
                return new CardSendResult(CardSendStatus.InvalidRequest);
            return await SendReservedAsync(ticket, new UsePoliceActiveRequest
            {
                discardCardInstanceId = cards[0].CardInstanceId, targetPlayerId = targetPlayerId
            }, token);
        }

        void IGamePacketReceiver.Receive(PoliceResultNotification packet)
        {
            if (!State.IsRoundActive || State.Job != PlayerJob.POLICE) return;
            var next = State.Copy();
            next.PoliceResults = Array.AsReadOnly(State.PoliceResults
                .Append((PlayerId: packet.targetPlayerId, IsMafia: packet.isMafia)).ToArray());
            Publish(next, GameChange.PoliceResult);
        }
    }
}
