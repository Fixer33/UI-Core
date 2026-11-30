using UnityEngine;

namespace UI
{
    /// <summary>
    /// Marks the plain root object <see cref="ViewService"/> parents its views under. A view that finds it among its
    /// parents when it wakes up was made by the service and must not register itself with the legacy
    /// <c>UIManager</c> (views placed in scenes do).
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class ViewServiceRoot : MonoBehaviour
    {
    }
}
