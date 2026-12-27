using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>
    /// 공격받으면 테이블 건너편의 공격자에게서 전기가 전선을 타고 다가옵니다. 전기의 위치가 곧 남은 시간입니다.
    /// 방어 카드를 누르는 입력은 DefenseSelectionUI가 받고, 여기서는 서버가 알린 결과를 보여 줍니다.
    /// </summary>
    public sealed class WireDefenseView : MonoBehaviour
    {
        [SerializeField] private GameObject _stage;
        [SerializeField] private CanvasGroup _group;
        [SerializeField] private RectTransform _scene;
        [SerializeField] private CharacterView _attacker;
        [SerializeField] private TMP_Text _name;
        [SerializeField] private WireGraphic _wire;
        [Tooltip("전선에 꽂히는 방어 카드")]
        [SerializeField] private RectTransform _cutter;
        [SerializeField] private TMP_Text _result;
        [SerializeField] private Image _flash;
        [SerializeField] private float _sceneRise = 260f;
        [Tooltip("전기보다 이만큼 앞을 끊습니다.")]
        [SerializeField, Range(0f, 0.5f)] private float _cutAhead = 0.14f;
        [SerializeField] private Color _blockedColor = new(0.55f, 0.75f, 1f);
        [SerializeField] private Color _hitColor = new(0.86f, 0.2f, 0.17f);

        private GameFlowController _flow;
        private Coroutine _playing;
        private double _deadline;
        private double _duration;
        private bool _incoming;

        /// <summary>막지 못한 전기가 나에게 닿기까지 걸리는 시간입니다.</summary>
        internal const float StrikeSeconds = 0.1f;

        internal bool IsOpen => _stage.activeInHierarchy;

        private float Progress => _duration <= 0 ? 1f
            : Mathf.Clamp01(1f - (float)((_deadline - Time.realtimeSinceStartupAsDouble) / _duration));

        private void Awake() => _stage.SetActive(false);

        private void OnEnable()
        {
            _flow = GameFlowController.Instance;
            if (_flow != null) _flow.StateChanged += OnStateChanged;
        }

        private void OnDisable()
        {
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            _playing = null;
            _incoming = false;
            _stage.SetActive(false);
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if (!_incoming)
            {
                if (state.GuardResponseDeadline is double deadline && state.TurnPlayerId is uint attacker)
                    Begin(state, attacker, deadline);
                return;
            }
            if (state.GuardResponseDeadline.HasValue) return;

            _incoming = false;
            if ((changes & GameChange.MorningAttackResult) != 0 && state.MorningAttack is { } attack &&
                attack.TargetPlayerId == state.LocalPlayerId)
                Play(attack.Blocked ? Block() : Hit(attack.TargetHp));
            else Play(Close()); // 공격자가 나갔거나 연결이 끊긴 경우
        }

        private void Begin(GameState state, uint attacker, double deadline)
        {
            _incoming = true;
            _deadline = deadline;
            _duration = deadline - Time.realtimeSinceStartupAsDouble;
            foreach (var member in state.Members)
                if (member.PlayerId == attacker)
                    _attacker.Show(new CharacterLook(member.HatId, member.FaceId, member.ColorId));
            _name.text = state.NicknameOf(attacker);
            _result.text = string.Empty;
            _cutter.gameObject.SetActive(false);
            _flash.color = Color.clear;
            _stage.SetActive(true);
            Play(Approach());
        }

        private void Play(IEnumerator motion)
        {
            if (_playing != null) StopCoroutine(_playing);
            _playing = StartCoroutine(motion);
        }

        private IEnumerator Approach()
        {
            for (float t = 0f; ; t += Time.unscaledDeltaTime / 0.18f)
            {
                float shown = 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 3f);
                _group.alpha = shown;
                // 전기가 가까워질수록 화면이 더 떨립니다.
                _scene.anchoredPosition = Vector2.down * (_sceneRise * (1f - shown)) + Random.insideUnitCircle * (Progress * 7f);
                _wire.Show(Progress);
                yield return null;
            }
        }

        private IEnumerator Block()
        {
            float cut = Mathf.Clamp(Progress + _cutAhead, 0.2f, 0.85f);
            float from = Progress;
            _group.alpha = 1f;
            _scene.anchoredPosition = Vector2.zero;
            _cutter.anchoredPosition = _wire.PointAt(cut);
            _cutter.gameObject.SetActive(true);
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.12f)
            {
                _cutter.localScale = Vector3.one * Mathf.Lerp(2.4f, 1f, t * t);
                _cutter.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(-35f, -8f, t));
                _wire.Show(Mathf.Lerp(from, cut, t));
                yield return null;
            }
            _cutter.localScale = Vector3.one;
            SetResult("막았다!", _blockedColor);
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.75f)
            {
                _wire.Show(cut, cut, 2f * (1f - t));
                _scene.anchoredPosition = Random.insideUnitCircle * (Mathf.Max(0f, 0.35f - t) * 50f);
                yield return null;
            }
            yield return Close();
        }

        private IEnumerator Hit(uint hp)
        {
            float from = Progress;
            _group.alpha = 1f;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / StrikeSeconds)
            {
                _wire.Show(Mathf.Lerp(from, 1f, t), burst: 1f + t);
                yield return null;
            }
            if (hp == 0)
            {
                // 기절은 FaintEffect의 정지 컷과 암전이 이어받습니다.
                _stage.SetActive(false);
                _playing = null;
                yield break;
            }
            SetResult("-1", _hitColor);
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.65f)
            {
                _flash.color = new Color(1f, 0.97f, 0.8f, 0.85f * Mathf.Max(0f, 1f - t * 2.5f));
                _wire.Show(1f, burst: 2f * (1f - t));
                _scene.anchoredPosition = Random.insideUnitCircle * (45f * (1f - t));
                yield return null;
            }
            yield return Close();
        }

        private void SetResult(string text, Color color)
        {
            _result.text = text;
            _result.color = color;
        }

        private IEnumerator Close()
        {
            float from = _group.alpha;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.2f)
            {
                _group.alpha = from * (1f - t);
                yield return null;
            }
            _stage.SetActive(false);
            _playing = null;
        }
    }
}
