using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>Follow camera. Mouse wheel / [ ] zoom between 0.7x and 1.3x of the framing; during a conversation it pushes in
    /// (OT2 does the same). The depth-of-field focus distance follows, so the tilt-shift look holds at every zoom.</summary>
    public class EchoCamera : MonoBehaviour
    {
        // Combat framing (handbook §242): closer and lower than the old map-like 0,11,-14, so pets and the target read as
        // the subject of the shot instead of dots in a landscape. Stage() shifts the shot toward a fight for a few seconds.
        public Transform target; public Vector3 offset = new Vector3(0, 6.4f, -9.6f); public float follow = 6.5f;
        public float zoom = 1f, talkZoom = 0.78f; float cur = 1f, baseFocus = -1f;
        [Header("Box-Garden Room Camera Bounds (opt-in)")]
        public bool useRoomBounds;
        public Vector4 roomWorldBounds = new Vector4(-26f, 26f, 0f, 36f); // minX, maxX, minZ, maxZ
        public float roomFloorY = 0f;
        public float roomNorthLookMargin = 10.5f;
        public float roomHorizontalSafety = 1.06f;
        public float dofFocusBias = 0f;
        /// <summary>Current framing multiplier (1 = default distance); tests use it to rebuild the expected follow pose.</summary>
        public float Cur => cur;
        DepthOfField dof; Camera cam; float punch, shake; static EchoCamera inst; Vector3 basePos; bool hasBase;
        Vector3 stageFocus; float stageWeight, stageUntil;
        Vector3 frameFocus; float frameDistance = 8f, frameWeight, frameUntil;
        /// <summary>Combat camera (handbook §503): `Lead` shifts the framed point toward where the player aims (world metres, eased by
        /// the follow), `Kick` shoves the camera along a world direction and springs back (cast recoil, heavy impacts).</summary>
        public static Vector3 Lead; Vector3 lead, kick;
        public static void Kick(Vector3 worldDir, float metres) { if (inst) inst.kick += worldDir.normalized * metres; }
        /// <summary>Hit feedback: a quick push-in (fraction of the framing distance) and a short shake.</summary>
        public static void Punch(float zoomIn, float shakeAmt) { if (inst) { inst.punch = Mathf.Max(inst.punch, zoomIn); inst.shake = Mathf.Max(inst.shake, shakeAmt); } }
        /// <summary>Compose toward a fight: shift the shot to the midpoint of player and focus point and pull in slightly.
        /// strength 0..1, seconds > 0; after it expires the camera glides back to the normal follow pose.</summary>
        public static void Stage(Vector3 focusPoint, float strength, float seconds)
        {
            if (!inst || seconds <= 0f) return;
            inst.stageFocus = focusPoint; inst.stageWeight = Mathf.Clamp01(strength);
            inst.stageUntil = Time.unscaledTime + seconds;
        }

        /// <summary>Temporarily frame world points using their bounding radius and camera FOV.
        /// The shot composes after Stage and blends back when it expires.</summary>
        public static void FrameAll(Vector3[] points, float strength, float seconds)
        {
            if (!inst || points == null || points.Length == 0 || seconds <= 0f) return;
            Vector3 center = Vector3.zero;
            for (int i = 0; i < points.Length; i++) center += points[i];
            center /= points.Length;
            float radius = 0f;
            for (int i = 0; i < points.Length; i++) radius = Mathf.Max(radius, Vector3.Distance(center, points[i]));
            if (!inst.cam) inst.cam = inst.GetComponent<Camera>();
            float halfFov = Mathf.Max(1f, inst.cam ? inst.cam.fieldOfView * 0.5f : 30f) * Mathf.Deg2Rad;
            inst.frameDistance = Mathf.Clamp((radius * 1.1f) / Mathf.Max(0.01f, Mathf.Sin(halfFov)), 8f, 16f);
            inst.frameFocus = center;
            inst.frameWeight = Mathf.Clamp01(strength);
            inst.frameUntil = Time.unscaledTime + seconds;
        }
        // Battle shot (EchoBattle, handbook §572): a low side-on stage camera. The pose blends in over ~0.7 s: pitch drops to `pitch`, the
        // camera backs off until `width` metres fill the frame, and BattleAim shifts / pushes in on whoever acts.
        bool btl; Vector3 btlFocus, btlAim, btlAimCur; float btlWidth = 9f, btlPitch = 17f, btlBlend, btlZoom, btlZoomCur; Quaternion baseRot; bool baseRotSet;
        public static void Battle(Vector3 focus, float width, float pitchDeg) { if (!inst) return; inst.btl = true; inst.btlFocus = focus; inst.btlWidth = width; inst.btlPitch = pitchDeg; }
        public static void BattleAim(Vector3 shift, float zoom) { if (inst) { inst.btlAim = shift; inst.btlZoom = zoom; } }
        public static void BattleEnd() { if (inst) { inst.btl = false; inst.btlAim = Vector3.zero; inst.btlZoom = 0f; inst.fxYaw = inst.fxPitch = inst.fxRoll = inst.fxZoom = 0f; inst.fxDirect = false; } }
        /// <summary>Instant cut back to exploration follow pose behind the exit shutter (prevents flying across from remote BattleStage).</summary>
        public static void BattleExitCut()
        {
            if (!inst) return;
            inst.btl = false; inst.btlBlend = 0f; inst.btlAim = inst.btlAimCur = Vector3.zero; inst.btlZoom = inst.btlZoomCur = 0f;
            inst.fxYaw = inst.fxPitch = inst.fxRoll = inst.fxZoom = 0f; inst.fxDirect = false; inst.cut = true;
            if (inst.baseRotSet) inst.transform.rotation = inst.baseRot;
        }
        // Cinematic offsets on top of the battle pose, authored by EchoBattle's coroutines: an orbit around the stage (yaw), a tilt (pitch / roll) and
        // an extra push-in (zoom). `direct` skips the follow smoothing so the authored curve is what the player sees.
        float fxYaw, fxPitch, fxRoll, fxZoom; bool fxDirect;
        public static void BattleFx(float yaw, float pitch, float roll, float zoom, bool direct) { if (inst) { inst.fxYaw = yaw; inst.fxPitch = pitch; inst.fxRoll = roll; inst.fxZoom = zoom; inst.fxDirect = direct; } }
        /// <summary>Hard cut into the battle pose (no 0.8 s slide from the exploration camera).</summary>
        public static void BattleCut() { if (inst) { inst.btl = true; inst.btlBlend = 1f; inst.cut = true; } }
        public static bool BattleShot => inst && inst.btlBlend > 0.01f;
        // Room shot (EchoInterior): hold on a room's centre at a distance that fits it, until Release.
        bool roomOn, cut; Vector3 roomFocus; float roomDist = 60f;
        public static bool RoomActive => inst && inst.roomOn;
        /// <summary>Frame a box-shaped room of the given size around `center`: the distance is solved from the FOV (vertical and
        /// horizontal) and the view pitch, so the whole cutaway fits with a small margin.</summary>
        public static void Room(Vector3 center, float width, float depth, float height)
        {
            if (!inst) return;
            if (!inst.cam) inst.cam = inst.GetComponent<Camera>();
            Vector3 vo = inst.offset.sqrMagnitude > 0.001f ? inst.offset.normalized : new Vector3(0f, 0.4f, -1f).normalized;
            float pitch = Mathf.Asin(Mathf.Clamp(vo.y, 0.05f, 0.95f));
            float vf = (inst.cam ? inst.cam.fieldOfView : 15f) * Mathf.Deg2Rad, aspect = inst.cam ? inst.cam.aspect : 16f / 9f;
            float tv = Mathf.Tan(vf * 0.5f), th = tv * aspect;
            float apparentH = depth * Mathf.Sin(pitch) + height * Mathf.Cos(pitch);
            inst.roomDist = Mathf.Max(width * 0.5f * 1.1f / th, apparentH * 0.5f * 1.18f / tv);
            inst.roomFocus = center; inst.roomOn = true; inst.cut = true;
        }
        /// <summary>Leave the room shot; the camera jumps straight back to the follow pose.</summary>
        /// <summary>The title screen hands the camera back: continue following from `pos` without a jump.</summary>
        public void Resume(Vector3 pos) { basePos = pos; hasBase = true; cut = false; }
        public static void Release() { if (inst) { inst.roomOn = false; inst.cut = true; } }

        void Awake()
        {
            inst = this; cam = GetComponent<Camera>(); baseRot = transform.rotation; baseRotSet = true;
            EchoWorldState.OnCameraPunchZoomShake -= Punch;
            EchoWorldState.OnCameraPunchZoomShake += Punch;
            EchoWorldState.OnCameraPunch -= Kick;
            EchoWorldState.OnCameraPunch += Kick;
        }

        void OnDestroy()
        {
            if (inst == this)
            {
                EchoWorldState.OnCameraPunchZoomShake -= Punch;
                EchoWorldState.OnCameraPunch -= Kick;
                inst = null;
            }
        }

        void Start()
        {
            cam = GetComponent<Camera>(); inst = this; if (!baseRotSet) { baseRot = transform.rotation; baseRotSet = true; }
            BindFocus();
        }

        void BindFocus(Volume roomVolume = null)
        {
            dof = null;
            if (useRoomBounds)
            {
                // Local zones also override DoF. Follow the room owner, independent of search order.
                var cycle = EchoDayNightController.Instance;
                if (!roomVolume && cycle && cycle.gameObject.scene == gameObject.scene && cycle.lightingAuthority)
                    roomVolume = cycle.lightingAuthority.globalVolume;
                TryBindFocus(roomVolume);
                return;
            }
            foreach (var v in FindObjectsByType<Volume>(FindObjectsSortMode.None))
                if (!v.GetComponent<EchoDof>() && TryBindFocus(v)) break;
        }

        bool TryBindFocus(Volume volume)
        {
            if (!volume || !volume.sharedProfile || !volume.sharedProfile.TryGet(out DepthOfField d)
                || !d.focusDistance.overrideState) return false;
            dof = d;
            baseFocus = d.focusDistance.value;
            return true;
        }

        // Bokeh uses view-space depth. Lateral displacement at a room edge must not shift focus.
        float TargetDepth() => Mathf.Max(.1f, Vector3.Dot(target.position + Vector3.up * .9f
            - transform.position, transform.forward) + dofFocusBias);

        void OnDisable()
        {
            if (useRoomBounds && dof && baseFocus > 0f) dof.focusDistance.value = baseFocus;
        }

        void LateUpdate()
        {
            if (!inst) inst = this;
            if (!target) return;
            float wheel = Input.mouseScrollDelta.y; if (Mathf.Abs(wheel) > 0.01f) zoom -= wheel * 0.06f;
            if (Input.GetKey(KeyCode.LeftBracket)) zoom -= Time.deltaTime * 0.5f; if (Input.GetKey(KeyCode.RightBracket)) zoom += Time.deltaTime * 0.5f;
            zoom = Mathf.Clamp(zoom, 0.7f, 1.3f);
            float want = (EchoWorldState.InDialogue ? zoom * talkZoom : zoom) * (1 - punch);
            float k = Time.unscaledDeltaTime; punch = Mathf.Lerp(punch, 0, 1 - Mathf.Exp(-9f * k)); shake = Mathf.Lerp(shake, 0, 1 - Mathf.Exp(-14f * k));
            cur = Mathf.Lerp(cur, want, 1 - Mathf.Exp(-4f * Time.deltaTime));
            // Follow pose lives in basePos; the Cinemachine impulse is added on top each frame, so the two never fight and
            // the camera returns exactly to the follow pose once the impulse decays.
            if (!hasBase) { basePos = transform.position; hasBase = true; }
            lead = Vector3.Lerp(lead, Lead, 1 - Mathf.Exp(-3.5f * Time.unscaledDeltaTime)); kick = Vector3.Lerp(kick, Vector3.zero, 1 - Mathf.Exp(-11f * k));
            Vector3 want2 = target.position + lead + offset * cur;
            if (Time.unscaledTime < stageUntil)
            {
                // Frame the fight: midpoint of player and the focus point, pulled in a little. Weight eases out on its own
                // when the stage expires because want2 returns to the plain follow pose.
                Vector3 mid = (target.position + stageFocus) * 0.5f;
                want2 = Vector3.Lerp(want2, mid + offset * cur * 0.88f, stageWeight);
            }
            float frameBlend = frameWeight * (Time.unscaledTime < frameUntil ? 1f : Mathf.Clamp01(1f - (Time.unscaledTime - frameUntil) / 0.35f));
            if (frameBlend > 0f)
            {
                Vector3 viewOffset = offset.sqrMagnitude > 0.001f ? offset.normalized : new Vector3(0f, 0.5f, -1f).normalized;
                want2 = Vector3.Lerp(want2, frameFocus + viewOffset * frameDistance, frameBlend);
            }
            else frameWeight = 0f;
            float dofScale = cur;
            if (roomOn)
            {
                Vector3 vo = offset.sqrMagnitude > 0.001f ? offset.normalized : new Vector3(0f, 0.4f, -1f).normalized;
                want2 = roomFocus + vo * roomDist; dofScale = roomDist / Mathf.Max(0.1f, offset.magnitude);
            }
            bool wasBtl = btlBlend > 0f; btlBlend = Mathf.MoveTowards(btlBlend, btl ? 1f : 0f, Time.unscaledDeltaTime / 0.8f); float be = btlBlend * btlBlend * (3f - 2f * btlBlend);
            Quaternion br = Quaternion.identity;
            if (btlBlend > 0f)
            {
                float vf = (cam ? cam.fieldOfView : 20f) * Mathf.Deg2Rad, tv = Mathf.Tan(vf * 0.5f), th = tv * (cam ? cam.aspect : 16f / 9f);
                btlAimCur = Vector3.Lerp(btlAimCur, btlAim, 1 - Mathf.Exp(-5f * k)); btlZoomCur = Mathf.Lerp(btlZoomCur, btlZoom, 1 - Mathf.Exp(-6f * k));
                float dist = Mathf.Max(btlWidth * 0.5f * 1.1f / th, 3.2f / tv) * (1f - btlZoomCur) * (1f - fxZoom);
                br = Quaternion.Euler(btlPitch + fxPitch, baseRot.eulerAngles.y + fxYaw, fxRoll);
                want2 = Vector3.Lerp(want2, btlFocus + btlAimCur - br * Vector3.forward * dist, be); dofScale = Mathf.Lerp(dofScale, dist / Mathf.Max(0.1f, offset.magnitude), be);
            }
            if (useRoomBounds && !roomOn && btlBlend < 0.01f)
                want2 = ClampCameraPositionToRoom(want2);
            if (cut || (fxDirect && btl)) { basePos = want2; cut = false; } else
            basePos = Vector3.Lerp(basePos, want2, 1 - Mathf.Exp(-follow * Time.deltaTime));
            transform.position = basePos;
            if (btlBlend > 0f) transform.rotation = Quaternion.Slerp(baseRot, br, be); else if (wasBtl && baseRotSet) transform.rotation = baseRot;
            if (shake > 0.002f) { float n = Time.unscaledTime * 38f; transform.position += new Vector3(Mathf.PerlinNoise(n, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, n) - 0.5f, 0) * 2f * shake; }   // fallback shake for callers that do not use the impulse bridge
            transform.position += EchoWorldState.SampleImpulseOffset(target.position) + kick;
            if (dof)
                dof.focusDistance.value = (useRoomBounds && target && !roomOn && btlBlend < 0.01f)
                    ? TargetDepth()
                    : baseFocus * dofScale;
            if (cam)
            {
                Vector3 focusPt = target.position + Vector3.up * 0.9f;
                if (btlBlend > 0.01f) focusPt = Vector3.Lerp(focusPt, btlFocus + btlAimCur + Vector3.up * 0.25f, be);
                var vp = cam.WorldToViewportPoint(focusPt);
                Shader.SetGlobalFloat("_EchoFocusY", vp.y);
                Shader.SetGlobalFloat("_EchoFocusDist", Vector3.Distance(cam.transform.position, focusPt));
            }   // tilt-shift & depth focus track battle stage plane cleanly
        }

        /// <summary>Frustum-aware clamping for Box-Garden small rooms: stops the camera cleanly before any edge exposes void.</summary>
        public Vector3 ClampCameraPositionToRoom(Vector3 desiredCamPos, float aspect = 0f)
        {
            if (!useRoomBounds) return desiredCamPos;
            if (!cam) cam = GetComponent<Camera>();
            float fovDeg = cam ? cam.fieldOfView : 26f;
            if (aspect <= .1f) aspect = (cam && cam.aspect > .1f) ? cam.aspect : 16f / 9f;
            float halfFovRad = fovDeg * 0.5f * Mathf.Deg2Rad;
            float pitchDeg = baseRotSet ? baseRot.eulerAngles.x : transform.eulerAngles.x;
            if (pitchDeg > 180f) pitchDeg -= 360f;
            float pitchRad = Mathf.Clamp(pitchDeg, 8f, 75f) * Mathf.Deg2Rad;

            float dist = Mathf.Max(2f, offset.magnitude * Mathf.Max(0.5f, cur));
            float edgeHalfW = dist * Mathf.Tan(halfFovRad) * aspect * roomHorizontalSafety;
            float minCamX = roomWorldBounds.x + edgeHalfW;
            float maxCamX = roomWorldBounds.y - edgeHalfW;
            if (minCamX > maxCamX)
                desiredCamPos.x = (roomWorldBounds.x + roomWorldBounds.y) * 0.5f;
            else
                desiredCamPos.x = Mathf.Clamp(desiredCamPos.x, minCamX, maxCamX);

            float bottomTan = Mathf.Tan(Mathf.Min(82f * Mathf.Deg2Rad, pitchRad + halfFovRad));
            float bottomDist = Mathf.Max(0.5f, (desiredCamPos.y - roomFloorY) / Mathf.Max(0.1f, bottomTan));
            float minCamZ = roomWorldBounds.z - bottomDist;

            float maxCamZ = (roomWorldBounds.w - roomNorthLookMargin) + offset.z * Mathf.Max(0.5f, cur);
            if (minCamZ > maxCamZ)
                desiredCamPos.z = (minCamZ + maxCamZ) * 0.5f;
            else
                desiredCamPos.z = Mathf.Clamp(desiredCamPos.z, minCamZ, maxCamZ);

            return desiredCamPos;
        }

        /// <summary>Snaps the camera to its clamped follow pose in Editor and syncs DoF focus distance to the target.</summary>
        public void SnapToTargetInEditor(Volume roomVolume = null)
        {
            if (!target) return;
            if (!cam) cam = GetComponent<Camera>();
            baseRot = transform.rotation;
            baseRotSet = true;
            cur = 1f;
            Vector3 desired = target.position + offset;
            if (useRoomBounds) desired = ClampCameraPositionToRoom(desired);
            transform.position = desired;
            basePos = desired;
            hasBase = true;
            BindFocus(roomVolume);
            if (dof) dof.focusDistance.Override(TargetDepth());
        }
    }
}
