using System;
using System.Collections.Generic;
using UnityEngine;

namespace Eden.Exhibition
{
    [CreateAssetMenu(fileName = "ExhibitionConfig", menuName = "Scriptable Objects/ExhibitionConfig")]
    public sealed class ExhibitionConfig : ScriptableObject
    {
        public enum PlayMode { Mixed, Attack, Pass }

        [Tooltip("이 PC에서 직접 만드는 방에만 자동으로 봇을 채웁니다. 기본값은 꺼짐입니다.")]
        [SerializeField] private bool _enableExhibitionMode;
        [Tooltip("사람을 포함한 목표 인원입니다. 방 정원을 넘지 않습니다.")]
        [SerializeField, Range(6, 12)] private int _targetPlayers = 6;
        [Tooltip("다른 관람객이 먼저 입장할 수 있도록 기다리는 시간입니다.")]
        [SerializeField, Min(0)] private float _joinDelaySeconds = 5f;
        [Tooltip("목표 인원이 모이고 방장 외 전원이 준비하면 게임을 시작합니다.")]
        [SerializeField] private bool _autoStart;
        [Tooltip("준비 완료 후 자동 시작까지의 시간(초)입니다.")]
        [SerializeField, Min(0)] private float _autoStartDelaySeconds = 3f;
        [Tooltip("1번 봇부터 최대 11개입니다. 공백, 중복, 16자 초과, 태그가 있는 이름은 Bot01 등의 기본 이름을 씁니다.")]
        [SerializeField] private string[] _botNicknames = Array.Empty<string>();
        [SerializeField] private PlayMode _botMode = PlayMode.Mixed;
        [SerializeField, Range(100, 5000)] private int _botActionDelayMs = 1300;

        public bool EnableExhibitionMode => _enableExhibitionMode;
        public int TargetPlayers => Mathf.Clamp(_targetPlayers, 6, 12);
        public float JoinDelaySeconds => Mathf.Max(0, _joinDelaySeconds);
        public bool AutoStart => _autoStart;
        public float AutoStartDelaySeconds => Mathf.Max(0, _autoStartDelaySeconds);
        public PlayMode BotMode => _botMode;
        public int BotActionDelayMs => Mathf.Clamp(_botActionDelayMs, 100, 5000);

        internal IEnumerable<string> BotNicknames()
        {
            // 빈 슬롯과 잘못된 설정도 서로 다른 기본 이름을 쓸 수 있도록 예약한다.
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i <= 11; i++) used.Add($"Bot{i:00}");
            for (int i = 0; i < 11; i++)
            {
                string name = i < _botNicknames.Length ? _botNicknames[i]?.Trim() : null;
                if (string.IsNullOrEmpty(name) || name.Length > 16 || name.Contains('<') || name.Contains('>') ||
                    Array.Exists(name.ToCharArray(), char.IsControl) || !used.Add(name))
                    name = $"Bot{i + 1:00}";
                yield return name;
            }
        }
    }
}
