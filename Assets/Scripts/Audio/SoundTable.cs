using System;
using UnityEngine;

namespace Eden.Audio
{
    public enum SoundId
    {
        ButtonClick = 0,
        CardClick = 1,
        TargetClick = 2,
        GameStart = 10,
        Morning = 11,
        Night = 12,
        MyTurn = 13,
        TimerTick = 14,
        CardDraw = 15,
        QuestComplete = 16,
        PlayerOut = 17,
        RoundResult = 18,
        Win = 19,
        Lose = 20,
        Faint = 21
    }

    /// <summary>소리와 음원의 연결표입니다. 음원을 바꿀 때는 Resources/SoundTable 에셋만 고칩니다.</summary>
    [CreateAssetMenu(fileName = "SoundTable", menuName = "Scriptable Objects/SoundTable")]
    public sealed class SoundTable : ScriptableObject
    {
        [Serializable]
        private struct Entry
        {
            public SoundId Id;
            public AudioClip Clip;
            [Range(0f, 1f)] public float Volume;
        }

        [Header("BGM (비워 두면 재생하지 않음)")]
        [SerializeField] private AudioClip _lobby;
        [SerializeField] private AudioClip _morning;
        [SerializeField] private AudioClip _night;
        [SerializeField] private AudioClip _result;

        [Header("효과음")]
        [SerializeField] private Entry[] _effects = Array.Empty<Entry>();

        public AudioClip Lobby => _lobby;
        public AudioClip Morning => _morning;
        public AudioClip Night => _night;
        public AudioClip Result => _result;

        public bool TryGet(SoundId id, out AudioClip clip, out float volume)
        {
            foreach (var entry in _effects)
            {
                if (entry.Id != id || entry.Clip == null)
                    continue;
                clip = entry.Clip;
                volume = entry.Volume;
                return true;
            }
            clip = null;
            volume = 0f;
            return false;
        }

#if UNITY_EDITOR
        /// <summary>SoundRoom에서 고른 음원을 에셋에 바로 저장합니다.</summary>
        public void SetClip(SoundId id, AudioClip clip)
        {
            int index = Array.FindIndex(_effects, entry => entry.Id == id);
            if (index < 0)
                return;
            _effects[index].Clip = clip;
            UnityEditor.EditorUtility.SetDirty(this);
            UnityEditor.AssetDatabase.SaveAssetIfDirty(this);
        }
#endif
    }
}
