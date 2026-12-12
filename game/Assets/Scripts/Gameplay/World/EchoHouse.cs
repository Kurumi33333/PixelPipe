using UnityEngine;

namespace EchoDemo
{
    /// <summary>The protagonist's house (handbook §222): the full exterior model outside, the floor-1 cutaway inside.
    /// Walking into the doorway swaps them, so the house is enterable without a scene change; the exterior colliders go
    /// away with it, and the camera occlusion fader handles the wall between the camera and the player.</summary>
    public class EchoHouse : MonoBehaviour
    {
        public Transform exterior, interior;
        public Vector3 doorCenter = new Vector3(0f, 1.5f, -6f), doorSize = new Vector3(4f, 4f, 4f);
        public Vector3 insideCenter = Vector3.zero, insideSize = new Vector3(12f, 6f, 9f);
        public bool Inside { get; private set; }

        EchoPlayer player; float retry;

        void Start() { Apply(false); }

        void Update()
        {
            if (!player)
            {
                retry -= Time.deltaTime; if (retry > 0f) return; retry = 1f;
                player = FindFirstObjectByType<EchoPlayer>(); if (!player) return;
            }
            var p = transform.InverseTransformPoint(player.transform.position);
            bool inDoor = InBox(p, doorCenter, doorSize), inHouse = InBox(p, insideCenter, insideSize);
            bool want = inHouse || (Inside && inDoor);   // stay inside while standing on the threshold
            if (want != Inside) { Inside = want; Apply(Inside); }
        }

        static bool InBox(Vector3 p, Vector3 c, Vector3 s) =>
            Mathf.Abs(p.x - c.x) <= s.x * 0.5f && Mathf.Abs(p.z - c.z) <= s.z * 0.5f;

        void Apply(bool on)
        {
            Debug.Log($"[House] inside={on} exterior={(exterior ? exterior.name : "null")} interior={(interior ? interior.name : "null")}");
            if (exterior) exterior.gameObject.SetActive(!on);
            if (interior) interior.gameObject.SetActive(on);
            var occ = EchoOcclusion.Instance;
            if (occ)
            {
                occ.Ignore.Clear();
                if (on && interior) foreach (var r in interior.GetComponentsInChildren<Renderer>(true)) occ.Ignore.Add(r);
            }
        }
    }
}
