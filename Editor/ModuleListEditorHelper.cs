using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UI.Editor
{
    public static class ModuleListEditorHelper
    {
        private static HashSet<string> _collapsedModules = new HashSet<string>();
        private static StyleSheet _styleSheet;

        /// <summary>Adds the module list stylesheet (tokens + classes) to the element.</summary>
        public static void ApplyStyles(VisualElement element)
        {
            if (_styleSheet == null)
            {
                foreach (var guid in AssetDatabase.FindAssets("ModuleList t:StyleSheet"))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!path.Contains("com.fixer33.ui-core")) continue;
                    _styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(path);
                    break;
                }
            }

            if (_styleSheet != null && !element.styleSheets.Contains(_styleSheet))
                element.styleSheets.Add(_styleSheet);
        }

        public static VisualElement CreateRoot()
        {
            var root = new VisualElement();
            root.AddToClassList("uic-root");
            ApplyStyles(root);
            return root;
        }

        public static Label CreateCaption(string text)
        {
            var label = new Label(text);
            label.AddToClassList("uic-caption");
            return label;
        }

        /// <summary>Row with the state's Enabled checkbox and its value. Value is dimmed when unchecked.</summary>
        public static void CreateStateField(VisualElement root, SerializedProperty property, string label, string caption)
        {
            if (property == null) return;

            if (root.Q("states-caption") == null)
            {
                var cap = CreateCaption(caption);
                cap.name = "states-caption";
                root.Add(cap);
            }

            var container = new VisualElement();
            container.AddToClassList("uic-state-row");

            var enabledProp = property.FindPropertyRelative("Enabled");
            var valueProp = property.FindPropertyRelative("Value");

            var toggle = new PropertyField(enabledProp, "");
            toggle.AddToClassList("uic-state-row__toggle");

            var field = new PropertyField(valueProp, label);
            field.style.flexGrow = 1;

            void Sync(bool enabled)
            {
                field.SetEnabled(enabled);
                container.EnableInClassList("uic-state-row--off", !enabled);
            }

            Sync(enabledProp.boolValue);
            toggle.RegisterValueChangeCallback(evt => Sync(evt.changedProperty.boolValue));

            container.Add(toggle);
            container.Add(field);
            root.Add(container);
        }

        public static void CreateModuleList(VisualElement root, SerializedProperty listProperty, Type baseModuleType, string title)
        {
            ApplyStyles(root);
            var container = new VisualElement();

            var headerRow = new VisualElement();
            headerRow.AddToClassList("uic-section-header");

            var label = new Label(title);
            label.AddToClassList("uic-section-title");
            headerRow.Add(label);

            var collapseAllButton = new Button(() => {
                for (int i = 0; i < listProperty.arraySize; i++)
                {
                    _collapsedModules.Add(GetPropertyKey(listProperty.GetArrayElementAtIndex(i)));
                }
                RebuildList(container.Q("list-container"), listProperty, baseModuleType);
            }) { text = "Collapse All" };
            collapseAllButton.AddToClassList("uic-btn");
            collapseAllButton.AddToClassList("uic-btn--ghost");
            headerRow.Add(collapseAllButton);

            container.Add(headerRow);

            var listContainer = new VisualElement();
            listContainer.name = "list-container";
            container.Add(listContainer);

            Action refreshList = () => RebuildList(listContainer, listProperty, baseModuleType);
            refreshList();

            var addButton = new Button(() => ShowAddModuleMenu(listProperty, baseModuleType, refreshList)) { text = "Add Module" };
            addButton.AddToClassList("uic-btn");
            addButton.AddToClassList("uic-btn--primary");
            container.Add(addButton);

            root.Add(container);
            root.Bind(listProperty.serializedObject);

            // Rebuild only if array size changes (e.g. undo/redo of add/remove)
            var lastArraySize = listProperty.arraySize;
            root.schedule.Execute(() => {
                if (listProperty.serializedObject != null && listProperty.serializedObject.targetObject != null)
                {
                    listProperty.serializedObject.Update();
                    if (listProperty.arraySize != lastArraySize)
                    {
                        lastArraySize = listProperty.arraySize;
                        refreshList();
                    }
                }
            }).Every(100);
        }

        private static string GetPropertyKey(SerializedProperty property)
        {
            return property.serializedObject.targetObject.GetInstanceID() + property.propertyPath;
        }

        private static void RebuildList(VisualElement container, SerializedProperty listProperty, Type baseModuleType)
        {
            container.Clear();
            listProperty.serializedObject.Update();

            for (int i = 0; i < listProperty.arraySize; i++)
            {
                int index = i;
                var property = listProperty.GetArrayElementAtIndex(index);
                string key = GetPropertyKey(property);
                bool isCollapsed = _collapsedModules.Contains(key);

                // Validation
                bool isValid = true;
                string error = null;
                var module = property.managedReferenceValue;
                if (module != null)
                {
                    var isValidMethod = module.GetType().GetMethod("IsValid");
                    if (isValidMethod != null)
                    {
                        object[] args = new object[] { null };
                        isValid = (bool)isValidMethod.Invoke(module, args);
                        error = (string)args[0];
                    }
                }

                var box = new VisualElement();
                box.AddToClassList("uic-module");
                if (!isValid) box.AddToClassList("uic-module--invalid");

                var header = new VisualElement();
                header.AddToClassList("uic-module__header");
                if (!isCollapsed) header.AddToClassList("uic-module__header--open");

                Action toggleFold = () => {
                    if (_collapsedModules.Contains(key))
                        _collapsedModules.Remove(key);
                    else
                        _collapsedModules.Add(key);
                    RebuildList(container, listProperty, baseModuleType);
                };

                var leftHeader = new VisualElement();
                leftHeader.AddToClassList("uic-module__left");
                // Clicking anywhere on the title area folds / unfolds (chevron is a plain button inside it)
                leftHeader.RegisterCallback<ClickEvent>(_ => toggleFold());

                var foldoutToggle = new Label(isCollapsed ? "▶" : "▼");
                foldoutToggle.AddToClassList("uic-chevron");
                leftHeader.Add(foldoutToggle);

                string typeName = "Missing Type";
                if (!string.IsNullOrEmpty(property.managedReferenceFullTypename))
                {
                    typeName = property.managedReferenceFullTypename.Split(' ').Last().Split('.').Last();
                }

                var typeLabel = new Label(typeName);
                typeLabel.AddToClassList("uic-module__title");
                leftHeader.Add(typeLabel);

                if (!isValid && isCollapsed)
                {
                    var badge = new Label("Invalid");
                    badge.AddToClassList("uic-badge");
                    leftHeader.Add(badge);
                }
                header.Add(leftHeader);

                var controls = new VisualElement();
                controls.style.flexDirection = FlexDirection.Row;
                controls.style.flexShrink = 0;

                var upButton = new Button(() => {
                    MoveItem(listProperty, index, -1, () => RebuildList(container, listProperty, baseModuleType));
                }) { text = "▲" };
                var downButton = new Button(() => {
                    MoveItem(listProperty, index, 1, () => RebuildList(container, listProperty, baseModuleType));
                }) { text = "▼" };
                var removeButton = new Button(() =>
                {
                    listProperty.serializedObject.Update();
                    if (index < listProperty.arraySize)
                    {
                        listProperty.DeleteArrayElementAtIndex(index);

                        if (index < listProperty.arraySize && listProperty.GetArrayElementAtIndex(index).managedReferenceValue == null)
                        {
                            listProperty.DeleteArrayElementAtIndex(index);
                        }

                        listProperty.serializedObject.ApplyModifiedProperties();
                        RebuildList(container, listProperty, baseModuleType);
                    }
                }) { text = "✕" };

                upButton.AddToClassList("uic-icon-btn");
                downButton.AddToClassList("uic-icon-btn");
                removeButton.AddToClassList("uic-icon-btn");

                controls.Add(upButton);
                controls.Add(downButton);
                controls.Add(removeButton);
                header.Add(controls);

                box.Add(header);

                if (!isCollapsed)
                {
                    var body = new VisualElement();
                    body.AddToClassList("uic-module__body");

                    if (!isValid)
                    {
                        var warning = new VisualElement();
                        warning.AddToClassList("uic-error");
                        var icon = new Label("⚠");
                        icon.AddToClassList("uic-error__icon");
                        var text = new Label(error);
                        text.AddToClassList("uic-error__text");
                        warning.Add(icon);
                        warning.Add(text);
                        body.Add(warning);
                    }

                    var propertyField = new PropertyField(property);
                    propertyField.label = "";
                    propertyField.BindProperty(property);
                    body.Add(propertyField);
                    box.Add(body);
                }

                container.Add(box);
            }
        }

        private static void MoveItem(SerializedProperty listProperty, int index, int direction, Action onComplete)
        {
            int newIndex = index + direction;
            if (newIndex >= 0 && newIndex < listProperty.arraySize)
            {
                listProperty.MoveArrayElement(index, newIndex);
                listProperty.serializedObject.ApplyModifiedProperties();
                onComplete?.Invoke();
            }
        }

        private static void ShowAddModuleMenu(SerializedProperty listProperty, Type baseModuleType, Action onComplete)
        {
            var menu = new GenericMenu();
            var types = TypeCache.GetTypesDerivedFrom(baseModuleType)
                .Where(t => !t.IsAbstract && t.IsClass);

            foreach (var type in types)
            {
                menu.AddItem(new GUIContent(type.Name), false, () =>
                {
                    int index = listProperty.arraySize;
                    listProperty.InsertArrayElementAtIndex(index);
                    var element = listProperty.GetArrayElementAtIndex(index);
                    element.managedReferenceValue = Activator.CreateInstance(type);
                    listProperty.serializedObject.ApplyModifiedProperties();
                    onComplete?.Invoke();
                });
            }
            menu.ShowAsContext();
        }
    }
}
