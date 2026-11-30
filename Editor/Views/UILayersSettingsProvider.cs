using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace UI.Editor
{
    /// <summary>Finds (or creates) the project's <see cref="UILayerSettings"/> asset.</summary>
    public static class UILayerSettingsAsset
    {
        private static UILayerSettings _cached;

        /// <summary>The asset at <see cref="UILayerSettings.DefaultAssetPath"/>, else the first one in the project, else null.</summary>
        public static UILayerSettings Find()
        {
            if (_cached != null)
                return _cached;

            var settings = AssetDatabase.LoadAssetAtPath<UILayerSettings>(UILayerSettings.DefaultAssetPath);
            if (settings != null)
                return _cached = settings;

            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(UILayerSettings)))
            {
                settings = AssetDatabase.LoadAssetAtPath<UILayerSettings>(AssetDatabase.GUIDToAssetPath(guid));
                if (settings != null)
                    return _cached = settings;
            }

            return null;
        }

        /// <summary><see cref="Find"/>, creating the asset at <see cref="UILayerSettings.DefaultAssetPath"/> when there is none.</summary>
        public static UILayerSettings GetOrCreate()
        {
            var settings = Find();
            if (settings != null)
                return settings;

            var folder = Path.GetDirectoryName(UILayerSettings.DefaultAssetPath)?.Replace('\\', '/');
            CreateFolders(folder);
            settings = ScriptableObject.CreateInstance<UILayerSettings>();
            settings.EnsureBuiltInLayers();
            AssetDatabase.CreateAsset(settings, UILayerSettings.DefaultAssetPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[UI Layers] Created {UILayerSettings.DefaultAssetPath}. Assign it on the Global Views module of the game states config.", settings);
            return settings;
        }

        private static void CreateFolders(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder))
                return;

            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            CreateFolders(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }

    /// <summary>Project Settings → Fixer33 → UI Layers: the ordered list of UI layers.</summary>
    internal sealed class UILayersSettingsProvider : SettingsProvider
    {
        private const string PATH = "Project/Fixer33/UI Layers";

        private UILayerSettings _settings;
        private SerializedObject _serialized;
        private SerializedProperty _layers;
        private SerializedProperty _bandSize;
        private ReorderableList _list;

        private UILayersSettingsProvider() : base(PATH, SettingsScope.Project,
            new HashSet<string> { "UI", "Layer", "Layers", "Canvas", "Sorting", "View", "Popup" })
        {
        }

        [SettingsProvider]
        public static SettingsProvider Create() => new UILayersSettingsProvider();

        public override void OnActivate(string searchContext, UnityEngine.UIElements.VisualElement rootElement) => Bind();

        public override void OnDeactivate()
        {
            _list = null;
            _serialized = null;
        }

        public override void OnGUI(string searchContext)
        {
            if (_settings == null || _serialized == null || _serialized.targetObject == null)
                Bind();
            if (_serialized == null)
                return;

            _serialized.Update();
            using (new EditorGUILayout.VerticalScope(new GUIStyle { padding = new RectOffset(10, 10, 6, 6) }))
            {
                EditorGUILayout.HelpBox(
                    "UI layers order the view canvases. A layer's sorting orders come from its position in the list " +
                    "(position × band size, up to the next band); drag layers to reorder them. Default and Popup " +
                    "always exist but can be moved anywhere. These don't use Unity's GameObject layers or Sorting " +
                    "Layers.", MessageType.None);

                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("Asset", _settings, typeof(UILayerSettings), false);

                EditorGUILayout.PropertyField(_bandSize);
                EditorGUILayout.Space();
                _list.DoLayoutList();

                var count = _layers.arraySize;
                if ((long)Mathf.Max(1, _bandSize.intValue) * count > short.MaxValue)
                    EditorGUILayout.HelpBox($"{count} layers × band size {_bandSize.intValue} exceeds the highest " +
                                            $"canvas sorting order ({short.MaxValue}).", MessageType.Warning);
            }

            if (_serialized.ApplyModifiedProperties())
                _settings.NotifyChanged();
        }

        private void Bind()
        {
            _settings = UILayerSettingsAsset.GetOrCreate();
            if (_settings.EnsureBuiltInLayers())
                EditorUtility.SetDirty(_settings);

            _serialized = new SerializedObject(_settings);
            _layers = _serialized.FindProperty("_layers");
            _bandSize = _serialized.FindProperty("_bandSize");
            _list = new ReorderableList(_serialized, _layers, true, true, true, true)
            {
                drawHeaderCallback = DrawHeader,
                drawElementCallback = DrawElement,
                elementHeight = EditorGUIUtility.singleLineHeight + 6,
                onAddCallback = AddLayer,
                onCanRemoveCallback = CanRemove,
            };
        }

        private static void DrawHeader(Rect rect)
        {
            var (name, hides, order) = Columns(rect, 14);
            EditorGUI.LabelField(name, "Layer (bottom to top)");
            EditorGUI.LabelField(hides, new GUIContent("Hides layers above",
                "Showing a view on this layer hides the views on every layer above it (like the old Main layer)"));
            EditorGUI.LabelField(order, "Sorting orders");
        }

        private void DrawElement(Rect rect, int index, bool active, bool focused)
        {
            var element = _layers.GetArrayElementAtIndex(index);
            var id = element.FindPropertyRelative("_id").stringValue;
            var nameProperty = element.FindPropertyRelative("_name");
            var hidesProperty = element.FindPropertyRelative("_hidesLayersAbove");
            var builtIn = id == ViewLayer.DefaultId || id == ViewLayer.PopupId;

            rect.y += 3;
            rect.height = EditorGUIUtility.singleLineHeight;
            var (name, hides, order) = Columns(rect, 0);

            using (new EditorGUI.DisabledScope(builtIn))
                nameProperty.stringValue = EditorGUI.TextField(name, nameProperty.stringValue);
            hidesProperty.boolValue = EditorGUI.Toggle(hides, hidesProperty.boolValue);

            var band = Mathf.Max(1, _bandSize.intValue);
            EditorGUI.LabelField(order, $"{index * band} – {index * band + band - 1}" + (builtIn ? "   (built in)" : ""),
                EditorStyles.miniLabel);
        }

        private static (Rect name, Rect hides, Rect order) Columns(Rect rect, float indent)
        {
            rect.xMin += indent;
            var nameWidth = rect.width * 0.4f;
            var hidesWidth = 130f;
            var name = new Rect(rect.x, rect.y, nameWidth - 8, rect.height);
            var hides = new Rect(rect.x + nameWidth, rect.y, hidesWidth, rect.height);
            var order = new Rect(rect.x + nameWidth + hidesWidth, rect.y, rect.width - nameWidth - hidesWidth, rect.height);
            return (name, hides, order);
        }

        private void AddLayer(ReorderableList list)
        {
            var index = _layers.arraySize;
            _layers.arraySize++;
            var element = _layers.GetArrayElementAtIndex(index);
            element.FindPropertyRelative("_id").stringValue = Guid.NewGuid().ToString("N");
            element.FindPropertyRelative("_name").stringValue = UniqueName("New Layer");
            element.FindPropertyRelative("_hidesLayersAbove").boolValue = false;
            list.index = index;
        }

        private bool CanRemove(ReorderableList list)
        {
            if (list.index < 0 || list.index >= _layers.arraySize)
                return false;

            var id = _layers.GetArrayElementAtIndex(list.index).FindPropertyRelative("_id").stringValue;
            return id != ViewLayer.DefaultId && id != ViewLayer.PopupId;
        }

        private string UniqueName(string baseName)
        {
            var names = new HashSet<string>();
            for (int i = 0; i < _layers.arraySize; i++)
                names.Add(_layers.GetArrayElementAtIndex(i).FindPropertyRelative("_name").stringValue);

            var name = baseName;
            for (int n = 2; names.Contains(name); n++)
                name = $"{baseName} {n}";
            return name;
        }
    }
}
