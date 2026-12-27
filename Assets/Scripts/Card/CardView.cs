using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>카드 앞면의 공통 표시만 담당합니다.</summary>
[DisallowMultipleComponent]
public sealed class CardView : MonoBehaviour
{
    [SerializeField] private Image _cardImage;
    [SerializeField] private Text _description;

    [Header("신규 획득 강조")]
    [SerializeField] private Image _acquisitionBorder;
    [SerializeField, ColorUsage(false)] private Color _borderColor = Color.white;
    [SerializeField, Min(1)] private int _pulseCount = 2;
    [SerializeField, Min(0.01f)] private float _highlightDuration = 1f;
    [SerializeField, Range(0f, 1f)] private float _minAlpha;
    [SerializeField, Range(0f, 1f)] private float _maxAlpha = 1f;
    private Coroutine _highlight;

    internal Sprite FaceSprite => _cardImage.sprite;

    internal void Apply(CardData data)
    {
        if (_cardImage == null || _description == null || _description.font == null)
            throw new InvalidOperationException($"{data.CardType} 카드의 이미지, 설명 또는 폰트 참조가 없습니다.");

        ResetHighlight();
        _cardImage.sprite = data.CardImage;
        _description.text = data.Description;
    }

    internal void HighlightAcquisition()
    {
        ResetHighlight();
        if (!isActiveAndEnabled || _acquisitionBorder == null || _highlightDuration <= 0f) return;
        _acquisitionBorder.gameObject.SetActive(true);
        _highlight = StartCoroutine(PulseBorder());
    }

    private IEnumerator PulseBorder()
    {
        var color = _borderColor;
        float start = Time.unscaledTime;
        for (float elapsed = 0f; elapsed < _highlightDuration; elapsed = Time.unscaledTime - start)
        {
            float phase = elapsed / _highlightDuration * _pulseCount;
            float intensity = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * phase);
            color.a = Mathf.Lerp(_minAlpha, _maxAlpha, intensity);
            _acquisitionBorder.color = color;
            yield return null;
        }
        _highlight = null;
        ResetHighlight();
    }

    private void OnDisable() => ResetHighlight();

    private void ResetHighlight()
    {
        if (_highlight != null)
        {
            StopCoroutine(_highlight);
            _highlight = null;
        }
        if (_acquisitionBorder == null) return;
        var color = _borderColor;
        color.a = 0f;
        _acquisitionBorder.color = color;
        _acquisitionBorder.gameObject.SetActive(false);
    }
}
