using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>공개된 사건을 짧은 문장으로 쌓아 보여 줍니다. 오래된 줄일수록 흐려집니다.</summary>
    public sealed class EventFeed : MonoBehaviour
    {
        [SerializeField] private TMP_Text _lineTemplate;
        [SerializeField, Min(1)] private int _maxLines = 6;

        private readonly List<TMP_Text> _lines = new();

        private void Awake() => _lineTemplate.gameObject.SetActive(false);

        public void Add(string message)
        {
            TMP_Text line;
            if (_lines.Count < _maxLines) line = Instantiate(_lineTemplate, _lineTemplate.transform.parent);
            else
            {
                line = _lines[0];
                _lines.RemoveAt(0);
            }
            line.text = message;
            line.gameObject.SetActive(true);
            line.transform.SetAsLastSibling();
            _lines.Add(line);
            for (int i = 0; i < _lines.Count; i++)
                _lines[i].alpha = Mathf.Lerp(1f, 0.3f, (_lines.Count - 1 - i) / (float)_maxLines);
        }
    }
}
