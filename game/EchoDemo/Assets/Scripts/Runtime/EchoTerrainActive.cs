using UnityEngine;

namespace EchoDemo
{
    /// <summary>Marks a scene that uses the EchoTerrain terraces (the 3D-scenery variant).</summary>
    [DefaultExecutionOrder(-100)]
    public class EchoTerrainActive : MonoBehaviour
    {
        void Awake() { EchoTerrain.Active = true; }
        void OnDestroy() { EchoTerrain.Active = false; }
    }
}
