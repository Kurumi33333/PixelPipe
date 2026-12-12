using UnityEngine;

namespace EchoDemo
{
    /// <summary>Lightweight main-asset ScriptableObject container for persisted baked sub-assets (Meshes, Materials, Textures) in Assets/Valley/Baked/.</summary>
    public class EchoBakedContainer : ScriptableObject
    {
        public string category;
    }
}
