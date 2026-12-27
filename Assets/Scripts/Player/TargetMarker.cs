using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>지목 가능한 플레이어 위에 조준경을 돌리고, 캐릭터 보이는 그림을 클릭 범위로 사용합니다.</summary>
[DisallowMultipleComponent]
public sealed class TargetMarker : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ICanvasRaycastFilter
{
    [SerializeField] private PlayerRegistry _players;
    [SerializeField] private RectTransform _crosshair;
    [SerializeField] private float _spinSpeed = 60f;
    [SerializeField] private float _hoverSpinSpeed = 240f;
    [SerializeField, Min(1f)] private float _hoverScale = 1.3f;
    [SerializeField, Min(1f)] private float _scaleSpeed = 14f;

    private static readonly Dictionary<Texture2D, Texture2D> ReadableCopies = new();

    private SpriteRenderer[] _renderers;
    private SpriteRenderer _tableSurface;
    private bool _hovered;
    private Image _dropImage;

    public void Follow(uint playerId)
    {
        // 게임 화면에서는 참가자 오브젝트와 자리에 앉은 캐릭터가 따로 있습니다.
        Component character = null;
        if (Eden.Game.SeatBoard.Current != null) character = Eden.Game.SeatBoard.Current.Find(playerId);
        else if (_players != null && _players.TryGetPlayer(playerId, out var player)) character = player;
        if (character == null)
            throw new InvalidOperationException($"조준경을 표시할 플레이어가 없습니다. ({playerId})");

        BindCharacter(character);
        Place();
        SortByDepth();
    }

    internal void BindCharacter(Component character)
    {
        var seat = character as Eden.Game.SeatView;
        _tableSurface = seat?.TableSurface;
        _renderers = seat != null ? seat.CharacterSprites : character.GetComponentsInChildren<SpriteRenderer>(true);
        if (_renderers.Length == 0)
            throw new InvalidOperationException($"{character.name}: 조준경을 표시할 SpriteRenderer가 없습니다.");
    }

    // 버튼이 없는 드롭 표시도 같은 픽셀 판정 및 회전 연출을 사용한다.
    internal RectTransform ShowDrop(bool visible, bool hovered, Color tint)
    {
        if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
        if (!visible) return null;
        if (_dropImage == null) _dropImage = _crosshair.GetComponent<Image>();
        _dropImage.color = tint;
        _hovered = hovered;
        Place();
        return _crosshair;
    }

    private void LateUpdate()
    {
        if (_renderers == null)
            return;

        float speed = _hovered ? _hoverSpinSpeed : _spinSpeed;
        _crosshair.Rotate(0f, 0f, -speed * Time.unscaledDeltaTime);
        // 드래그용은 ShowDrop에서 배치하고 CardDropResolver에서 크기를 조절한다.
        if (_dropImage != null) return;
        Place();
        _crosshair.localScale = Vector3.Lerp(_crosshair.localScale,
            Vector3.one * (_hovered ? _hoverScale : 1f), _scaleSpeed * Time.unscaledDeltaTime);
    }

    // 조준경이 꺼져 있어도 캐릭터의 현재 표시 영역을 구할 수 있다.
    internal bool TryGetCharacterScreenRect(Camera world, out Rect screenRect)
    {
        screenRect = default;
        if (_renderers == null || world == null) return false;
        Bounds? bounds = null;
        foreach (var sprite in _renderers)
        {
            if (sprite == null || !sprite.enabled || !sprite.gameObject.activeInHierarchy || sprite.sprite == null)
                continue;
            var current = sprite.bounds;
            if (bounds.HasValue)
                current.Encapsulate(bounds.Value);
            bounds = current;
        }

        if (!bounds.HasValue) return false;
        var min = world.WorldToScreenPoint(bounds.Value.min);
        var max = world.WorldToScreenPoint(bounds.Value.max);
        screenRect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return true;
    }

    private void Place()
    {
        if (!TryGetCharacterScreenRect(Camera.main, out var screenRect)) return;
        var parent = (RectTransform)transform.parent;
        var canvas = GetComponentInParent<Canvas>(true).rootCanvas;
        var ui = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenRect.min, ui, out var min);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenRect.max, ui, out var max);

        var rect = (RectTransform)transform;
        rect.localPosition = (min + max) * 0.5f;
        rect.sizeDelta = max - min;
    }

    // 캐릭터가 겹치면 화면 아래쪽(앞자리) 캐릭터가 먼저 클릭되게 합니다.
    private void SortByDepth()
    {
        var parent = transform.parent;
        for (int i = 0; i < parent.childCount; i++)
        {
            var other = parent.GetChild(i);
            if (other != transform && other.TryGetComponent<TargetMarker>(out var marker) &&
                marker._renderers != null && other.localPosition.y < transform.localPosition.y)
            {
                transform.SetSiblingIndex(i);
                return;
            }
        }
    }

    // 사각 영역이나 헐거운 메시가 옆자리를 가리지 않도록 그림이 실제로 보이는 픽셀만 클릭을 받습니다.
    public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
    {
        var world = Camera.main;
        if (_renderers == null || world == null)
            return false;

        return ContainsCharacterPixel(world.ScreenToWorldPoint(screenPoint), _renderers, _tableSurface);
    }

    internal static bool ContainsCharacterPixel(Vector3 point, SpriteRenderer[] renderers, SpriteRenderer tableSurface)
    {
        foreach (var renderer in renderers)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                renderer.color.a <= 0f || renderer.sprite == null) continue;
            var bounds = renderer.bounds;
            if (point.x < bounds.min.x || point.x > bounds.max.x ||
                point.y < bounds.min.y || point.y > bounds.max.y) continue;
            if (!IsOpaque(renderer.sprite, renderer.transform.InverseTransformPoint(point))) continue;

            // 캐릭터를 맞힌 경우에만 중앙 상판의 불투명 픽셀에 가려졌는지 검사한다.
            return tableSurface == null || !tableSurface.enabled || !tableSurface.gameObject.activeInHierarchy ||
                   tableSurface.sprite == null || !IsOpaque(tableSurface.sprite, tableSurface.transform.InverseTransformPoint(point));
        }
        return false;
    }

    private static bool IsOpaque(Sprite sprite, Vector2 point)
    {
        var area = sprite.textureRect;
        Vector2 pixel = point * sprite.pixelsPerUnit + sprite.pivot - sprite.textureRectOffset;
        if (pixel.x < 0f || pixel.y < 0f || pixel.x >= area.width || pixel.y >= area.height)
            return false;
        return GetReadableCopy(sprite.texture).GetPixel((int)(area.x + pixel.x), (int)(area.y + pixel.y)).a > 0.1f;
    }

    // 캐릭터 텍스처는 읽기가 꺼져 있으므로 텍스처마다 한 번만 복사해 둡니다.
    private static Texture2D GetReadableCopy(Texture2D source)
    {
        if (ReadableCopies.TryGetValue(source, out var copy) && copy != null)
            return copy;

        var target = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
        var previous = RenderTexture.active;
        Graphics.Blit(source, target);
        RenderTexture.active = target;
        copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
        copy.Apply();
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(target);
        return ReadableCopies[source] = copy;
    }

    public void OnPointerEnter(PointerEventData eventData) => _hovered = true;

    public void OnPointerExit(PointerEventData eventData) => _hovered = false;
}
