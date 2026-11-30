using System.Collections.Generic;
using Core.Layout;
using Core.Utilities;

namespace UI
{
    /// <summary>
    /// Picks the variant of a view for a platform and screen layout: the first variant that matches wins, and the
    /// last one is the default when none matches. Pure and allocation free, so it can run again for every view when
    /// the layout changes (compare the result with <see cref="ViewInstanceInfo.VariantIndex"/>).
    /// </summary>
    public static class ViewVariantSelector
    {
        /// <returns>The index of the variant to use, or -1 when there are no variants.</returns>
        public static int Select(IReadOnlyList<ViewVariant> variants, PlatformSpecification platform, ScreenLayout layout)
        {
            if (variants == null || variants.Count == 0)
                return -1;

            for (int i = 0; i < variants.Count; i++)
            {
                if (variants[i] != null && variants[i].Matches(platform, layout))
                    return i;
            }

            return variants.Count - 1;
        }

        /// <summary><see cref="Select(IReadOnlyList{ViewVariant}, PlatformSpecification, ScreenLayout)"/> with the
        /// layout's own platform (<see cref="ScreenLayout.Platform"/>, from <c>PlatformUtility.CurrentPlatform</c>).</summary>
        public static int Select(IReadOnlyList<ViewVariant> variants, ScreenLayout layout) =>
            Select(variants, layout.Platform, layout);

        /// <inheritdoc cref="Select(IReadOnlyList{ViewVariant}, ScreenLayout)"/>
        public static int Select(ViewEntry entry, ScreenLayout layout) => Select(entry?.Variants, layout.Platform, layout);
    }
}
