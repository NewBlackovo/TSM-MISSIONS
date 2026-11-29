using Barotrauma.Items.Components;
using Barotrauma;

namespace Tsmspace.Items
{
    partial class VideoScreenComponent : ItemComponent
    {
#if CLIENT
        private Barotrauma.Media.Video currentVideo;
#endif

        [Editable, Serialize(true, IsPropertySaveable.Yes)]
        public bool ShowVideo { get; set; }

        [Editable, Serialize(false, IsPropertySaveable.Yes)]
        public bool IsPaused { get; set; }

        public VideoScreenComponent(Item item, ContentXElement element) : base(item, element)
        {
            IsActive = true;
        }
    }
}
