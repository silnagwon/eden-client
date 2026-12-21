using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

[CustomEditor(typeof(Card), true)]
public sealed class CardEditor : Editor
{
    private SerializedObject _view;
    private CardFactory _previewFactory;
    private CardDatabase _previewDatabase;
    private CardDatabase _onlyDatabase;
    private int _databaseCount;

    private void OnEnable()
    {
        FindDatabases();
        EditorApplication.projectChanged += FindDatabases;
        Undo.undoRedoPerformed += Repaint;
        Undo.postprocessModifications += OnModified;
    }

    private void OnDisable()
    {
        EditorApplication.projectChanged -= FindDatabases;
        Undo.undoRedoPerformed -= Repaint;
        Undo.postprocessModifications -= OnModified;
        _view?.Dispose();
        _view = null;
    }

    private void FindDatabases()
    {
        var guids = AssetDatabase.FindAssets("t:CardDatabase");
        _databaseCount = guids.Length;
        _onlyDatabase = guids.Length == 1
            ? AssetDatabase.LoadAssetAtPath<CardDatabase>(AssetDatabase.GUIDToAssetPath(guids[0]))
            : null;
        Repaint();
    }

    // 잠근 Inspector에서도 다른 창의 DB 및 팩토리 편집을 반영합니다.
    private UndoPropertyModification[] OnModified(UndoPropertyModification[] changes)
    {
        foreach (var change in changes)
        {
            if (change.currentValue?.target is CardDatabase or CardFactory or CardView or Text)
            {
                Repaint();
                break;
            }
        }
        return changes;
    }

    public override bool RequiresConstantRepaint()
    {
        return target is Card card && Application.IsPlaying(card) && !card.IsInitialized;
    }

    public override void OnInspectorGUI()
    {
        var card = (Card)target;
        DrawDefaultInspector();

        EditorGUILayout.LabelField("카드 정보", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("CardType", card.CardType.ToString());
        EditorGUILayout.LabelField("종류 ID (클라이언트)", ((uint)card.CardType).ToString());
        EditorGUILayout.LabelField("CardInstanceId", card.IsInitialized
            ? card.CardInstanceId.ToString() : "초기화 전");

        EditorGUILayout.Space();
        DrawView(card.GetComponent<CardView>());
        EditorGUILayout.Space();
        DrawPreview(card.CardType);
    }

    private void DrawView(CardView view)
    {
        EditorGUILayout.LabelField("CardView 참조", EditorStyles.boldLabel);
        if (view == null)
        {
            EditorGUILayout.HelpBox("카드 루트에 CardView가 없습니다.", MessageType.Error);
            return;
        }

        // 실제 필드 소유자인 CardView에 Undo 및 프리팹 오버라이드를 기록합니다.
        if (_view == null || _view.targetObject != view)
        {
            _view?.Dispose();
            _view = new SerializedObject(view);
        }

        _view.Update();
        var image = _view.FindProperty("_cardImage");
        var description = _view.FindProperty("_description");
        EditorGUILayout.PropertyField(image);
        EditorGUILayout.PropertyField(description);
        _view.ApplyModifiedProperties();

        if (image.objectReferenceValue == null)
            EditorGUILayout.HelpBox("Card Image에 Image를 연결하세요.", MessageType.Warning);
        if (description.objectReferenceValue is not Text text || text == null)
            EditorGUILayout.HelpBox("Description에 Text를 연결하세요.", MessageType.Warning);
        else if (text.font == null)
            EditorGUILayout.HelpBox("Description의 Text에 폰트가 없습니다.", MessageType.Warning);
    }

    private CardDatabase DrawDatabaseSource()
    {
        _previewFactory = (CardFactory)EditorGUILayout.ObjectField(
            "Factory", _previewFactory, typeof(CardFactory), true);

        if (_previewFactory != null)
        {
            using var factory = new SerializedObject(_previewFactory);
            var database = factory.FindProperty("_database").objectReferenceValue as CardDatabase;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Database", database, typeof(CardDatabase), false);
            if (database == null)
                EditorGUILayout.HelpBox("선택한 팩토리에 CardDatabase가 없습니다.", MessageType.Warning);
            return database;
        }

        // 자동으로 찾은 DB는 명시적인 선택과 구분하여 DB 추가 시 자동 선택을 해제합니다.
        var selected = _previewDatabase != null ? _previewDatabase : _onlyDatabase;
        EditorGUI.BeginChangeCheck();
        selected = (CardDatabase)EditorGUILayout.ObjectField("Database", selected, typeof(CardDatabase), false);
        if (EditorGUI.EndChangeCheck())
            _previewDatabase = selected;

        if (selected != null)
            return selected;
        if (_databaseCount == 0)
            EditorGUILayout.HelpBox("프로젝트에 CardDatabase가 없습니다.", MessageType.Warning);
        else
            EditorGUILayout.HelpBox($"CardDatabase가 {_databaseCount}개 있습니다. 미리볼 Factory 또는 Database를 선택하세요.", MessageType.Info);
        return null;
    }

    private void DrawPreview(CardType type)
    {
        EditorGUILayout.LabelField("미리보기 (저장되지 않음)", EditorStyles.boldLabel);
        var database = DrawDatabaseSource();
        if (database == null)
            return;

        if (!database.TryGetCardData(type, out var data))
        {
            EditorGUILayout.HelpBox($"{type} 데이터가 없거나 중복되었습니다. Database의 검증 결과를 확인하세요.",
                MessageType.Warning);
            return;
        }

        if (data.CardImage == null)
            EditorGUILayout.HelpBox($"{type} 이미지가 없습니다.", MessageType.Warning);
        else
            CardDatabaseEditor.DrawSprite(this, data.CardImage, 128);

        if (string.IsNullOrWhiteSpace(data.Description))
            EditorGUILayout.HelpBox($"{type} 설명이 없습니다.", MessageType.Warning);
        else
            EditorGUILayout.LabelField(data.Description, EditorStyles.wordWrappedLabel);
    }
}
