using System;
using Core.Utilities;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UIElements;
using Zenject;

#pragma warning disable CS0618 // The legacy API refers to itself

namespace UI
{
    /// <summary>
    /// The legacy UI installer. It keeps working: it makes one global "Legacy" scope of its prefabs (plus the
    /// matching override), preloaded and kept for the whole session, in the view service, and shows the start view.
    /// <see cref="UIManager"/> forwards to the service.
    /// </summary>
    /// <remarks>
    /// With a <c>GameStatesConfig</c> in the project the legacy scope joins the service of its Global Views module;
    /// without one the installer binds its own service. Install it after the Game States Installer.
    /// </remarks>
    [Obsolete("UIInstaller is replaced by game states: put the views into a Global Views module (global) or a State " +
              "Views module (per state) as ViewEntry objects with Addressable prefabs. " +
              "See Documentation/Migration 1.x to 2.0.md in com.fixer33.ui-core.")]
    [CreateAssetMenu(fileName = "UI Installer", menuName = "Installers/UI", order = 0)]
    public class UIInstaller : ScriptableObjectInstaller
    {
        [SerializeField] private EventSystem _eventSystemPrefab;
        [SerializeField] private TypeReference<IView> _startViewType;
        [SerializeField] private GameObject[] _baseViewPrefabs = Array.Empty<GameObject>();
        [SerializeField] private UIViewCollectionOverrideBase[] _viewCollectionOverrides = Array.Empty<UIViewCollectionOverrideBase>();
        [SerializeField] private PlatformDependentReference<StyleSheet> _additionalUIStyle;
        [Tooltip("Only used when the project has no Game States Config (the installer then makes its own view " +
                 "service). Empty: Default and Popup plus the legacy layers")]
        [SerializeField] private UILayerSettings _layers;

        public override void InstallBindings()
        {
            Container.Bind<StyleSheet>().FromInstance(_additionalUIStyle.Get());

            var viewPrefabs = SelectViewPrefabs(_baseViewPrefabs, _viewCollectionOverrides);
            var startViewType = _startViewType != null && _startViewType.IsSet ? _startViewType.Get() : null;
            LegacyUi.Install(Container, startViewType, viewPrefabs, _eventSystemPrefab, _layers);
        }

        /// <summary>The prefabs the installer uses: the base prefabs, replaced by the first override that
        /// <see cref="UIViewCollectionOverrideBase.CanBeUsed"/>.</summary>
        public static GameObject[] SelectViewPrefabs(GameObject[] basePrefabs, UIViewCollectionOverrideBase[] overrides)
        {
            var viewPrefabs = basePrefabs;
            foreach (var collectionOverride in overrides)
            {
                if (collectionOverride.CanBeUsed() == false)
                    continue;

                viewPrefabs = collectionOverride.CreateViewPrefabArray(basePrefabs);
                break;
            }

            return viewPrefabs;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            bool isModified = false;

            for (var i = 0; i < _baseViewPrefabs.Length; i++)
            {
                if (_baseViewPrefabs[i] && _baseViewPrefabs[i].GetComponent<IView>() != null)
                    continue;

                isModified = true;
                _baseViewPrefabs[i] = null;
            }

            if (isModified)
                UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
