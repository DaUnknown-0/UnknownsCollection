using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace UnknownsCollection {
    // Cheap reads for code that runs every frame.
    //
    // Through the interop layer every Unity "!= null", every PlayerControl.LocalPlayer.Data and every Time.time is a
    // full il2cpp_runtime_invoke, and each bool or float it returns is boxed on the il2cpp heap first. The members
    // here read the same native fields directly. Results are identical to the calls they stand for (checked against
    // the disassembly of the game and of UnityEngine.CoreModule); if an offset cannot be resolved, everything falls
    // back to the ordinary call.
    internal static unsafe class UCFast {
        // Reads a static reference field and keeps the managed wrapper as long as the field holds the same object.
        // The wrapper pins its native object, so an equal pointer always means the same object.
        internal sealed class StaticRef<T> where T : Il2CppObjectBase {
            private readonly IntPtr slotField;
            private readonly Func<T> slow;
            private IntPtr lastPtr;
            private T last;

            internal StaticRef(Type owner, IntPtr ownerClass, string name, Func<T> slow) {
                this.slow = slow;
                try {
                    RuntimeHelpers.RunClassConstructor(owner.TypeHandle);
                    IntPtr f = ownerClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(ownerClass, name);
                    if (f == IntPtr.Zero) return;
                    IL2CPP.il2cpp_runtime_class_init(ownerClass);
                    slotField = f;
                } catch { }
            }

            internal IntPtr Raw {
                get {
                    if (slotField == IntPtr.Zero) return slow()?.Pointer ?? IntPtr.Zero;
                    IntPtr p = IntPtr.Zero;
                    IL2CPP.il2cpp_field_static_get_value(slotField, &p);
                    return p;
                }
            }

            internal T Value {
                get {
                    if (slotField == IntPtr.Zero) return slow();
                    IntPtr p = IntPtr.Zero;
                    IL2CPP.il2cpp_field_static_get_value(slotField, &p);
                    if (p == lastPtr) return last;
                    T v = p == IntPtr.Zero ? null : slow();
                    last = v;
                    lastPtr = v == null ? IntPtr.Zero : p;
                    return v;
                }
            }
        }

        private static readonly bool ready;
        private static readonly int offCachedPtr, offPlayerId, offPlayerData, offIsDead, offDisconnected, offItems, offSize,
            offHostId, offClientId, offCollider, offOwnerId;

        private static readonly StaticRef<PlayerControl> me;
        private static readonly StaticRef<AmongUsClient> client;
        private static readonly StaticRef<MeetingHud> meeting;
        private static readonly StaticRef<ExileController> exile;
        private static readonly StaticRef<ShipStatus> ship;
        private static readonly StaticRef<HudManager> hud;
        private static readonly StaticRef<Il2CppSystem.Collections.Generic.List<PlayerControl>> players;

        static UCFast() {
            me = new(typeof(PlayerControl), Cls<PlayerControl>(), "LocalPlayer", () => PlayerControl.LocalPlayer);
            players = new(typeof(PlayerControl), Cls<PlayerControl>(), "AllPlayerControls", () => PlayerControl.AllPlayerControls);
            client = new(typeof(AmongUsClient), Cls<AmongUsClient>(), "Instance", () => AmongUsClient.Instance);
            meeting = new(typeof(MeetingHud), Cls<MeetingHud>(), "Instance", () => MeetingHud.Instance);
            exile = new(typeof(ExileController), Cls<ExileController>(), "Instance", () => ExileController.Instance);
            ship = new(typeof(ShipStatus), Cls<ShipStatus>(), "Instance", () => ShipStatus.Instance);
            hud = new(typeof(DestroyableSingleton<HudManager>), Cls<DestroyableSingleton<HudManager>>(), "_instance",
                () => DestroyableSingleton<HudManager>._instance);
            try {
                offCachedPtr = Off<UObject>("m_CachedPtr");
                offPlayerId = Off<PlayerControl>("PlayerId");
                offPlayerData = Off<PlayerControl>("CachedPlayerData");
                offIsDead = Off<NetworkedPlayerInfo>("IsDead");
                offDisconnected = Off<NetworkedPlayerInfo>("Disconnected");
                offItems = Off<Il2CppSystem.Collections.Generic.List<PlayerControl>>("_items");
                offSize = Off<Il2CppSystem.Collections.Generic.List<PlayerControl>>("_size");
                offHostId = Off<InnerNet.InnerNetClient>("HostId");
                offClientId = Off<InnerNet.InnerNetClient>("ClientId");
                offCollider = Off<PlayerControl>("Collider");
                offOwnerId = Off<InnerNet.InnerNetObject>("OwnerId");
                ready = true;
            } catch (Exception e) {
                UnknownsCollectionPlugin.Logger?.LogWarning("[Fast] direct reads unavailable, using the normal calls: " + e.Message);
            }
        }

        private static IntPtr Cls<T>() {
            try {
                RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
                return Il2CppClassPointerStore<T>.NativeClassPtr;
            } catch { return IntPtr.Zero; }
        }

        private static int Off<T>(string name) {
            IntPtr f = IL2CPP.il2cpp_class_get_field_from_name(Cls<T>(), name);
            int off = f == IntPtr.Zero ? 0 : (int)IL2CPP.il2cpp_field_get_offset(f);
            if (off < 2 * IntPtr.Size) throw new MissingFieldException(typeof(T).Name, name);
            return off;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Live(IntPtr o) => o != IntPtr.Zero && *(IntPtr*)(o + offCachedPtr) != IntPtr.Zero;

        /// <summary>Native object of a living Unity object, Zero for null, destroyed or when direct reads are off.</summary>
        internal static IntPtr Ptr(UObject o) {
            if (o is null || !ready) return IntPtr.Zero;
            IntPtr p = o.Pointer;
            return Live(p) ? p : IntPtr.Zero;
        }

        internal static IntPtr ColliderOf(PlayerControl p) {
            IntPtr raw = Ptr(p);
            if (raw == IntPtr.Zero) return IntPtr.Zero;
            IntPtr c = *(IntPtr*)(raw + offCollider);
            return Live(c) ? c : IntPtr.Zero;
        }

        // --- Unity objects ---

        /// <summary>Same answer as Unity's "o != null": there is an object and it has not been destroyed.</summary>
        internal static bool Exists(this UObject o) {
            if (o is null) return false;
            return ready ? *(IntPtr*)(o.Pointer + offCachedPtr) != IntPtr.Zero : o != null;
        }

        /// <summary>Same answer as Unity's "o == null".</summary>
        internal static bool Gone(this UObject o) => !Exists(o);

        /// <summary>Same answer as Unity's "a == b".</summary>
        internal static bool Same(UObject a, UObject b) {
            if (a is null) return !Exists(b);
            if (b is null) return !Exists(a);
            return ReferenceEquals(a, b) || a.Pointer == b.Pointer;
        }

        // --- singletons (the same object the game's own static would return, null included) ---

        internal static PlayerControl Me => me.Value;
        internal static AmongUsClient Client => client.Value;
        internal static MeetingHud Meeting => meeting.Value;
        internal static ExileController Exile => exile.Value;
        internal static ShipStatus Ship => ship.Value;

        /// <summary>The living HudManager or null. Not HudManager.Instance: that getter builds an empty one when none exists.</summary>
        internal static HudManager Hud {
            get {
                HudManager h = hud.Value;
                return Exists(h) ? h : null;
            }
        }

        internal static bool MeetingUp => ready ? Live(meeting.Raw) : MeetingHud.Instance != null;
        internal static bool ExileUp => ready ? Live(exile.Raw) : ExileController.Instance != null;
        internal static bool InMeeting => MeetingUp || ExileUp;

        internal static bool AmHost {
            get {
                if (!ready) return AmongUsClient.Instance != null && AmongUsClient.Instance.AmHost;
                IntPtr c = client.Raw;
                return Live(c) && *(int*)(c + offHostId) == *(int*)(c + offClientId);
            }
        }

        /// <summary>AmOwner: this client controls the networked object.</summary>
        internal static bool Mine(this InnerNet.InnerNetObject o) {
            IntPtr p = Ptr(o), c = p == IntPtr.Zero ? IntPtr.Zero : client.Raw;
            return Live(c) ? *(int*)(p + offOwnerId) == *(int*)(c + offClientId) : o.AmOwner;
        }

        // --- players ---

        private struct InfoSlot { internal IntPtr Ptr; internal NetworkedPlayerInfo Info; }
        private static readonly InfoSlot[] infos = new InfoSlot[256];

        /// <summary>PlayerControl.Data. The getter returns its cached info while that is alive and only searches otherwise.</summary>
        internal static NetworkedPlayerInfo Info(this PlayerControl p) {
            if (!ready) return p.Data;
            IntPtr raw = p.Pointer;
            IntPtr d = *(IntPtr*)(raw + offPlayerData);
            if (!Live(d)) return p.Data;
            ref InfoSlot slot = ref infos[*(byte*)(raw + offPlayerId)];
            if (slot.Ptr != d) {
                slot.Info = p.CachedPlayerData;
                slot.Ptr = d;
            }
            return slot.Info;
        }

        /// <summary>Exists, has data, is neither dead nor disconnected.</summary>
        internal static bool IsAlive(PlayerControl p) {
            if (!Exists(p)) return false;
            if (ready) {
                IntPtr d = *(IntPtr*)(p.Pointer + offPlayerData);
                if (Live(d)) return *(byte*)(d + offIsDead) == 0 && *(byte*)(d + offDisconnected) == 0;
            }
            NetworkedPlayerInfo info = p.Data;
            return Exists(info) && !info.IsDead && !info.Disconnected;
        }

        internal static bool IsMe(PlayerControl p) {
            if (!Exists(p)) return false;
            PlayerControl l = Me;
            if (!Exists(l)) return false;
            return ready ? *(byte*)(p.Pointer + offPlayerId) == *(byte*)(l.Pointer + offPlayerId) : p.PlayerId == l.PlayerId;
        }

        private static PlayerControl[] list = Array.Empty<PlayerControl>();
        private static IntPtr[] listPtrs = Array.Empty<IntPtr>();

        /// <summary>
        /// PlayerControl.AllPlayerControls as a managed array: for foreach and LINQ, never write to it. The same array is
        /// returned until somebody joins or leaves; then a new one is built, so a running loop keeps its own snapshot.
        /// </summary>
        internal static PlayerControl[] Players {
            get {
                if (!ready) return PlayerControl.AllPlayerControls.ToArray();
                IntPtr l = players.Raw;
                int n = l == IntPtr.Zero ? 0 : *(int*)(l + offSize);
                IntPtr* items = n == 0 ? null : (IntPtr*)(*(IntPtr*)(l + offItems) + 4 * IntPtr.Size);   // array header: class, monitor, bounds, length
                IntPtr[] known = listPtrs;
                if (known.Length == n) {
                    int i = 0;
                    while (i < n && known[i] == items[i]) i++;
                    if (i == n) return list;
                }
                var ptrs = new IntPtr[n];
                var result = new PlayerControl[n];
                for (int i = 0; i < n; i++) {
                    ptrs[i] = items[i];
                    if (ptrs[i] != IntPtr.Zero) result[i] = Il2CppInterop.Runtime.Runtime.Il2CppObjectPool.Get<PlayerControl>(ptrs[i]);
                }
                list = result;
                listPtrs = ptrs;
                return result;
            }
        }

        /// <summary>Helpers.playerById: the first player in AllPlayerControls with this id, or null.</summary>
        internal static PlayerControl Player(byte id) {
            if (!ready) return TheOtherRoles.Helpers.playerById(id);
            PlayerControl[] all = Players;
            IntPtr[] ptrs = listPtrs;
            for (int i = 0; i < ptrs.Length; i++)
                if (ptrs[i] != IntPtr.Zero && *(byte*)(ptrs[i] + offPlayerId) == id) return all[i];
            return null;
        }
    }

    // Engine getters and setters called at their native address (the same functions the game's own code calls through
    // il2cpp_resolve_icall, cdecl): no runtime_invoke, no boxed return value, no wrapper for the transform in between.
    // The native side must never see a destroyed object, so a dead one takes the ordinary call, which throws as usual.
    internal static unsafe class UCEngine {
        internal static IntPtr Icall(string name) {
            try { return IL2CPP.il2cpp_resolve_icall("UnityEngine." + name); } catch { return IntPtr.Zero; }
        }

        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte>
            goActive = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Icall("GameObject::get_activeSelf"),
            goInScene = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Icall("GameObject::get_activeInHierarchy"),
            behaviourUp = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Icall("Behaviour::get_isActiveAndEnabled"),
            rendererOn = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Icall("Renderer::get_enabled");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr>
            compTransform = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Icall("Component::get_transform"),
            goTransform = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Icall("GameObject::get_transform"),
            compObject = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Icall("Component::get_gameObject"),
            getSprite = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Icall("SpriteRenderer::get_sprite");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte, void>
            goSetActive = (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)Icall("GameObject::SetActive"),
            rendererSet = (delegate* unmanaged[Cdecl]<IntPtr, byte, void>)Icall("Renderer::set_enabled");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>
            getPos = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)Icall("Transform::get_position_Injected"),
            getLocalPos = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)Icall("Transform::get_localPosition_Injected"),
            getLocalScale = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)Icall("Transform::get_localScale_Injected"),
            setPos = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)Icall("Transform::set_position_Injected"),
            setLocalPos = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)Icall("Transform::set_localPosition_Injected"),
            setLocalScale = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, void>)Icall("Transform::set_localScale_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Color*, void>
            getColor = (delegate* unmanaged[Cdecl]<IntPtr, Color*, void>)Icall("SpriteRenderer::get_color_Injected"),
            setColor = (delegate* unmanaged[Cdecl]<IntPtr, Color*, void>)Icall("SpriteRenderer::set_color_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector2*, void>
            getOffset = (delegate* unmanaged[Cdecl]<IntPtr, Vector2*, void>)Icall("Collider2D::get_offset_Injected");

        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Vector2*, void>
            getVelocity = (delegate* unmanaged[Cdecl]<IntPtr, Vector2*, void>)Icall("Rigidbody2D::get_velocity_Injected"),
            setVelocity = (delegate* unmanaged[Cdecl]<IntPtr, Vector2*, void>)Icall("Rigidbody2D::set_velocity_Injected");

        /// <summary>velocity *= factor.</summary>
        internal static void ScaleVelocity(this Rigidbody2D body, float factor) {
            IntPtr p = UCFast.Ptr(body);
            if (p == IntPtr.Zero || getVelocity == null || setVelocity == null) { body.velocity *= factor; return; }
            Vector2 v; getVelocity(p, &v);
            v.x *= factor; v.y *= factor;
            setVelocity(p, &v);
        }

        // Pointer of the living transform/game object behind a component or game object, Zero when anything is missing.
        private static IntPtr Tr(Component c) {
            IntPtr p = UCFast.Ptr(c);
            if (p == IntPtr.Zero || compTransform == null) return IntPtr.Zero;
            p = compTransform(p);
            return UCFast.Live(p) ? p : IntPtr.Zero;
        }
        private static IntPtr Tr(GameObject g) {
            IntPtr p = UCFast.Ptr(g);
            if (p == IntPtr.Zero || goTransform == null) return IntPtr.Zero;
            p = goTransform(p);
            return UCFast.Live(p) ? p : IntPtr.Zero;
        }
        private static IntPtr Go(Component c) {
            IntPtr p = UCFast.Ptr(c);
            if (p == IntPtr.Zero || compObject == null) return IntPtr.Zero;
            p = compObject(p);
            return UCFast.Live(p) ? p : IntPtr.Zero;
        }

        /// <summary>activeSelf of the object (of the component's object).</summary>
        internal static bool IsOn(this GameObject g) {
            IntPtr p = UCFast.Ptr(g);
            return p != IntPtr.Zero && goActive != null ? goActive(p) != 0 : g.activeSelf;
        }
        internal static bool IsOn(this Component c) {
            IntPtr p = Go(c);
            return p != IntPtr.Zero && goActive != null ? goActive(p) != 0 : c.gameObject.activeSelf;
        }
        /// <summary>activeInHierarchy.</summary>
        internal static bool IsOnInScene(this GameObject g) {
            IntPtr p = UCFast.Ptr(g);
            return p != IntPtr.Zero && goInScene != null ? goInScene(p) != 0 : g.activeInHierarchy;
        }
        internal static bool IsOnInScene(this Component c) {
            IntPtr p = Go(c);
            return p != IntPtr.Zero && goInScene != null ? goInScene(p) != 0 : c.gameObject.activeInHierarchy;
        }
        /// <summary>isActiveAndEnabled.</summary>
        internal static bool IsUp(this Behaviour b) {
            IntPtr p = UCFast.Ptr(b);
            return p != IntPtr.Zero && behaviourUp != null ? behaviourUp(p) != 0 : b.isActiveAndEnabled;
        }

        /// <summary>SetActive; does nothing when the object is already in that state (as the engine does).</summary>
        internal static void Show(this GameObject g, bool on) {
            IntPtr p = UCFast.Ptr(g);
            if (p == IntPtr.Zero || goActive == null || goSetActive == null) { g.SetActive(on); return; }
            if (goActive(p) != 0 != on) g.SetActive(on);
        }
        internal static void Show(this Component c, bool on) {
            IntPtr p = Go(c);
            if (p == IntPtr.Zero || goActive == null || goActive(p) != 0 != on) c.gameObject.SetActive(on);
        }

        /// <summary>renderer.enabled.</summary>
        internal static bool IsDrawn(this Renderer r) {
            IntPtr p = UCFast.Ptr(r);
            return p != IntPtr.Zero && rendererOn != null ? rendererOn(p) != 0 : r.enabled;
        }

        /// <summary>renderer.sprite != null.</summary>
        internal static bool HasSprite(this SpriteRenderer r) {
            IntPtr p = UCFast.Ptr(r);
            return p != IntPtr.Zero && getSprite != null ? UCFast.Live(getSprite(p)) : r.sprite.Exists();
        }

        /// <summary>renderer.sprite == s, for a living s.</summary>
        internal static bool Shows(this SpriteRenderer r, Sprite s) {
            IntPtr p = UCFast.Ptr(r);
            return p != IntPtr.Zero && getSprite != null && s is not null ? getSprite(p) == s.Pointer : UCFast.Same(r.sprite, s);
        }

        internal static void SetOn(this Renderer r, bool on) {
            IntPtr p = UCFast.Ptr(r);
            if (p != IntPtr.Zero && rendererOn != null && rendererSet != null) {
                if (rendererOn(p) != 0 != on) rendererSet(p, on ? (byte)1 : (byte)0);
            } else r.enabled = on;
        }

        /// <summary>transform.position / localPosition / localScale of the object or component.</summary>
        internal static Vector3 WorldPos(this Component c) {
            IntPtr t = Tr(c);
            if (t == IntPtr.Zero || getPos == null) return c.transform.position;
            Vector3 v; getPos(t, &v); return v;
        }
        internal static Vector3 WorldPos(this GameObject g) {
            IntPtr t = Tr(g);
            if (t == IntPtr.Zero || getPos == null) return g.transform.position;
            Vector3 v; getPos(t, &v); return v;
        }
        internal static Vector3 LocalPos(this Component c) {
            IntPtr t = Tr(c);
            if (t == IntPtr.Zero || getLocalPos == null) return c.transform.localPosition;
            Vector3 v; getLocalPos(t, &v); return v;
        }
        internal static Vector3 LocalPos(this GameObject g) {
            IntPtr t = Tr(g);
            if (t == IntPtr.Zero || getLocalPos == null) return g.transform.localPosition;
            Vector3 v; getLocalPos(t, &v); return v;
        }
        internal static Vector3 LocalScale(this Component c) {
            IntPtr t = Tr(c);
            if (t == IntPtr.Zero || getLocalScale == null) return c.transform.localScale;
            Vector3 v; getLocalScale(t, &v); return v;
        }
        internal static Vector3 LocalScale(this GameObject g) {
            IntPtr t = Tr(g);
            if (t == IntPtr.Zero || getLocalScale == null) return g.transform.localScale;
            Vector3 v; getLocalScale(t, &v); return v;
        }

        internal static void SetWorldPos(this Component c, Vector3 v) {
            IntPtr t = Tr(c);
            if (t != IntPtr.Zero && setPos != null) setPos(t, &v); else c.transform.position = v;
        }
        internal static void SetWorldPos(this GameObject g, Vector3 v) {
            IntPtr t = Tr(g);
            if (t != IntPtr.Zero && setPos != null) setPos(t, &v); else g.transform.position = v;
        }
        internal static void SetLocalPos(this Component c, Vector3 v) {
            IntPtr t = Tr(c);
            if (t != IntPtr.Zero && setLocalPos != null) setLocalPos(t, &v); else c.transform.localPosition = v;
        }
        internal static void SetLocalPos(this GameObject g, Vector3 v) {
            IntPtr t = Tr(g);
            if (t != IntPtr.Zero && setLocalPos != null) setLocalPos(t, &v); else g.transform.localPosition = v;
        }
        internal static void SetLocalScale(this Component c, Vector3 v) {
            IntPtr t = Tr(c);
            if (t != IntPtr.Zero && setLocalScale != null) setLocalScale(t, &v); else c.transform.localScale = v;
        }
        internal static void SetLocalScale(this GameObject g, Vector3 v) {
            IntPtr t = Tr(g);
            if (t != IntPtr.Zero && setLocalScale != null) setLocalScale(t, &v); else g.transform.localScale = v;
        }

        internal static Color Tint(this SpriteRenderer r) {
            IntPtr p = UCFast.Ptr(r);
            if (p == IntPtr.Zero || getColor == null) return r.color;
            Color c; getColor(p, &c); return c;
        }
        internal static void SetTint(this SpriteRenderer r, Color c) {
            IntPtr p = UCFast.Ptr(r);
            if (p != IntPtr.Zero && setColor != null) setColor(p, &c); else r.color = c;
        }

        /// <summary>PlayerControl.GetTruePosition: transform position plus the collider's offset.</summary>
        internal static Vector2 TruePos(this PlayerControl p) {
            IntPtr t = Tr(p), col = UCFast.ColliderOf(p);
            if (t == IntPtr.Zero || col == IntPtr.Zero || getPos == null || getOffset == null) return p.GetTruePosition();
            Vector3 v; getPos(t, &v);
            Vector2 o; getOffset(col, &o);
            return new Vector2(v.x + o.x, v.y + o.y);
        }
    }

    // Shadows UnityEngine.Input for this mod in the same way. These are the engine functions themselves, so a lock that
    // hooks them (typing into a note) still covers every key read here.
    internal static unsafe class Input {
        private static readonly delegate* unmanaged[Cdecl]<int, byte>
            key = (delegate* unmanaged[Cdecl]<int, byte>)UCEngine.Icall("Input::GetKeyInt"),
            keyDown = (delegate* unmanaged[Cdecl]<int, byte>)UCEngine.Icall("Input::GetKeyDownInt"),
            mouse = (delegate* unmanaged[Cdecl]<int, byte>)UCEngine.Icall("Input::GetMouseButton"),
            mouseDown = (delegate* unmanaged[Cdecl]<int, byte>)UCEngine.Icall("Input::GetMouseButtonDown");
        private static readonly delegate* unmanaged[Cdecl]<Vector3*, void>
            mousePos = (delegate* unmanaged[Cdecl]<Vector3*, void>)UCEngine.Icall("Input::get_mousePosition_Injected");

        internal static bool GetKey(KeyCode k) => key != null ? key((int)k) != 0 : UnityEngine.Input.GetKey(k);
        internal static bool GetKeyDown(KeyCode k) => keyDown != null ? keyDown((int)k) != 0 : UnityEngine.Input.GetKeyDown(k);
        internal static bool GetMouseButton(int b) => mouse != null && (uint)b <= 2 ? mouse(b) != 0 : UnityEngine.Input.GetMouseButton(b);
        internal static bool GetMouseButtonDown(int b) => mouseDown != null && (uint)b <= 2 ? mouseDown(b) != 0 : UnityEngine.Input.GetMouseButtonDown(b);
        internal static bool GetMouseButtonUp(int b) => UnityEngine.Input.GetMouseButtonUp(b);
        internal static Vector3 mousePosition {
            get {
                if (mousePos == null) return UnityEngine.Input.mousePosition;
                Vector3 v; mousePos(&v); return v;
            }
        }
        internal static Vector2 mouseScrollDelta => UnityEngine.Input.mouseScrollDelta;
        internal static string inputString => UnityEngine.Input.inputString;
        internal static bool anyKeyDown => UnityEngine.Input.anyKeyDown;
        internal static float GetAxis(string axis) => UnityEngine.Input.GetAxis(axis);
    }

    // Shadows UnityEngine.Time for this mod: the same native functions without the boxed return value.
    internal static unsafe class Time {
        private static readonly delegate* unmanaged[Cdecl]<float> fTime = F("time"), fDelta = F("deltaTime"),
            fUnscaled = F("unscaledTime"), fUnscaledDelta = F("unscaledDeltaTime"), fReal = F("realtimeSinceStartup");
        private static readonly delegate* unmanaged[Cdecl]<int> fFrame = (delegate* unmanaged[Cdecl]<int>)UCEngine.Icall("Time::get_frameCount");

        private static delegate* unmanaged[Cdecl]<float> F(string name) => (delegate* unmanaged[Cdecl]<float>)UCEngine.Icall("Time::get_" + name);

        internal static float time => fTime != null ? fTime() : UnityEngine.Time.time;
        internal static float deltaTime => fDelta != null ? fDelta() : UnityEngine.Time.deltaTime;
        internal static float unscaledTime => fUnscaled != null ? fUnscaled() : UnityEngine.Time.unscaledTime;
        internal static float unscaledDeltaTime => fUnscaledDelta != null ? fUnscaledDelta() : UnityEngine.Time.unscaledDeltaTime;
        internal static float realtimeSinceStartup => fReal != null ? fReal() : UnityEngine.Time.realtimeSinceStartup;
        internal static int frameCount => fFrame != null ? fFrame() : UnityEngine.Time.frameCount;
    }

    // The PingTracker line: the game rewrites that text every frame, and each postfix that adds a line used to read it
    // into a new managed string, build the result and hand the engine another copy. In between two changes the text that
    // came in last time gives the text that went out last time, so the finished il2cpp string is simply put back. Looked
    // at anew four times a second and on every click (the line can be clicked open).
    internal static unsafe class PingMemo {
        private static string cameIn, wentOut;
        private static IntPtr native, setText;
        private static IntPtr pin;
        private static float until;
        private static readonly int textAt = At("m_text"), dirtyAt = At("m_IsTextBackingStringDirty");

        private static int At(string slotField) {
            try {
                RuntimeHelpers.RunClassConstructor(typeof(TMPro.TMP_Text).TypeHandle);
                IntPtr f = IL2CPP.il2cpp_class_get_field_from_name(Il2CppClassPointerStore<TMPro.TMP_Text>.NativeClassPtr, slotField);
                return f == IntPtr.Zero ? 0 : (int)IL2CPP.il2cpp_field_get_offset(f);
            } catch { return 0; }
        }

        private static bool Says(IntPtr label, string s) {
            IntPtr n = *(IntPtr*)(label + textAt);
            return n != IntPtr.Zero && s != null
                && new ReadOnlySpan<char>((void*)(n + 2 * IntPtr.Size + 4), *(int*)(n + 2 * IntPtr.Size)).SequenceEqual(s);
        }

        /// <summary>True when the label already carries, or has just been given, last time's result.</summary>
        internal static bool Serve(TMPro.TMP_Text t) {
            if (native == IntPtr.Zero || Time.realtimeSinceStartup >= until || Input.GetMouseButtonDown(0)) return false;
            IntPtr p = UCFast.Ptr(t);
            if (p == IntPtr.Zero || *(byte*)(p + dirtyAt) != 0) return false;
            if (Says(p, wentOut)) return true;
            if (!Says(p, cameIn)) return false;
            void** args = stackalloc void*[1];
            args[0] = (void*)native;
            IntPtr error = IntPtr.Zero;
            IL2CPP.il2cpp_runtime_invoke(setText, p, args, ref error);
            return error == IntPtr.Zero;
        }

        /// <summary>After a full pass: what the label said before and what it says now.</summary>
        internal static void Remember(TMPro.TMP_Text t, string before, string after) {
            until = Time.realtimeSinceStartup + 0.25f;
            if (string.Equals(before, cameIn, StringComparison.Ordinal) && string.Equals(after, wentOut, StringComparison.Ordinal)) return;
            native = IntPtr.Zero;
            IntPtr p = UCFast.Ptr(t);
            if (p == IntPtr.Zero || textAt == 0 || dirtyAt == 0) return;
            if (setText == IntPtr.Zero) {
                IntPtr m = IL2CPP.il2cpp_class_get_method_from_name(Il2CppClassPointerStore<TMPro.TMP_Text>.NativeClassPtr, "set_text", 1);
                if (m != IntPtr.Zero) setText = IL2CPP.il2cpp_object_get_virtual_method(p, m);
                if (setText == IntPtr.Zero) return;
            }
            if (!Says(p, after)) return;
            if (pin != IntPtr.Zero) IL2CPP.il2cpp_gchandle_free(pin);
            native = *(IntPtr*)(p + textAt);
            pin = IL2CPP.il2cpp_gchandle_new(native, false);
            cameIn = before;
            wentOut = after;
        }
    }
}
