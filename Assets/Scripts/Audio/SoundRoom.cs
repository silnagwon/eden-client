using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Audio
{
    /// <summary>등록된 BGM과 효과음을 하나씩 들어보는 확인용 씬입니다. 빌드에는 포함하지 않습니다.</summary>
    public sealed class SoundRoom : MonoBehaviour
    {
        [Serializable]
        private struct Candidates
        {
            public SoundId Id;
            public AudioClip[] Clips;
        }

        [SerializeField] private Button _template;
        [SerializeField] private Transform _bgmList;
        [SerializeField] private Transform _sfxList;
        [SerializeField] private Slider _bgmVolume;
        [SerializeField] private Slider _sfxVolume;
        [SerializeField] private TMP_Text _nowPlaying;
        [SerializeField] private Candidates[] _candidates = Array.Empty<Candidates>();

        private void Start()
        {
            var player = SoundPlayer.Instance;
            if (player == null)
            {
                _nowPlaying.text = "SoundTable 에셋이 없습니다";
                return;
            }

            var table = player.Table;
            AddBgm("로비", table.Lobby);
            AddBgm("낮", table.Morning);
            AddBgm("밤", table.Night);
            AddBgm("결과", table.Result);
            Add(_bgmList, "멈춤", true, () => PlayBgm("없음", null));

            foreach (SoundId id in Enum.GetValues(typeof(SoundId)))
                AddSfx(table, id);

            _bgmVolume.SetValueWithoutNotify(player.BgmVolume);
            _sfxVolume.SetValueWithoutNotify(player.SfxVolume);
            _bgmVolume.onValueChanged.AddListener(value => player.BgmVolume = value);
            _sfxVolume.onValueChanged.AddListener(value => player.SfxVolume = value);
            PlayBgm("없음", null);
        }

        private void OnDisable()
        {
            if (SoundPlayer.Instance != null)
                SoundPlayer.Instance.EndPreview();
        }

        private void AddBgm(string label, AudioClip clip) =>
            Add(_bgmList, label, clip != null, () => PlayBgm(label, clip));

        private void PlayBgm(string label, AudioClip clip)
        {
            SoundPlayer.Instance.Preview(clip);
            _nowPlaying.text = $"재생 중: {label}";
        }

        private void AddSfx(SoundTable table, SoundId id)
        {
            bool hasClip = table.TryGet(id, out var current, out _);
            var button = Add(_sfxList, NameOf(id), hasClip, () => SoundPlayer.Play(id));
#if UNITY_EDITOR
            var clips = Array.Find(_candidates, entry => entry.Id == id).Clips;
            if (clips == null || clips.Length < 2)
                return;

            int index = Mathf.Max(0, Array.IndexOf(clips, current));
            var label = button.GetComponentInChildren<TMP_Text>(true);

            void Show() => label.text = $"{NameOf(id)} {index + 1}/{clips.Length}";
            void Step(int direction)
            {
                index = (index + direction + clips.Length) % clips.Length;
                table.SetClip(id, clips[index]);
                Show();
                SoundPlayer.Instance.StopEffects();
                SoundPlayer.Play(id);
            }

            Show();
            Connect(button, "Prev", () => Step(-1));
            Connect(button, "Next", () => Step(1));
#endif
        }

        private static void Connect(Button owner, string child, Action onClick)
        {
            var button = owner.transform.Find(child).GetComponent<Button>();
            button.onClick.AddListener(() => onClick());
            button.gameObject.SetActive(true);
        }

        private Button Add(Transform parent, string label, bool hasClip, Action play)
        {
            var button = Instantiate(_template, parent, false);
            button.GetComponentInChildren<TMP_Text>(true).text = hasClip ? label : $"{label} (비어 있음)";
            button.interactable = hasClip;
            button.onClick.AddListener(() => play());
            button.gameObject.SetActive(true);
            return button;
        }

        private static string NameOf(SoundId id) => id switch
        {
            SoundId.ButtonClick => "버튼 클릭",
            SoundId.CardClick => "카드 클릭",
            SoundId.TargetClick => "타깃 지목",
            SoundId.GameStart => "게임 시작",
            SoundId.Morning => "낮 시작",
            SoundId.Night => "밤 시작",
            SoundId.MyTurn => "내 턴",
            SoundId.TimerTick => "마지막 5초",
            SoundId.CardDraw => "카드 받기",
            SoundId.QuestComplete => "퀘스트 완료",
            SoundId.PlayerOut => "플레이어 퇴장",
            SoundId.RoundResult => "라운드 결과",
            SoundId.Win => "승리",
            SoundId.Lose => "패배",
            SoundId.Faint => "기절",
            _ => id.ToString()
        };
    }
}
