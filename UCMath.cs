/*
 * Unity's small value types and Mathf, computed in plain .NET.
 *
 * Through Il2CppInterop every constructor, operator and property of UnityEngine.Vector2, Vector3, Color and
 * Quaternion, and every call into UnityEngine.Mathf, is a call through il2cpp_runtime_invoke, and each one that returns
 * a value leaves a box on the il2cpp heap. Only the raw fields are free.
 *
 * A type of this namespace wins over the one from "using UnityEngine", so the code of this mod uses the types below
 * without having to change. They have the same memory layout and the same formulas as Unity's and convert both ways
 * without a call. They are internal on purpose: other mods compile against UC and read it by reflection, so everything
 * public keeps the real UnityEngine type, and the compiler rejects a public signature that does not.
 *
 * Rules when writing code here:
 *   - "var p = transform.position" gives Unity's own type and every calculation with p crosses over again. Write
 *     "Vector3 p = transform.position", or "var p = transform.WorldPos()" (UCEngine).
 *   - Harmony patch parameters, typeof(...) in patch attributes, values read by reflection ("is UnityEngine.Vector3")
 *     and Il2Cpp arrays need the real type.
 *   - A role class whose own "Color" field hides the type writes Rgba.white, Rgba.Lerp(...).
 */
global using Rgba = UnknownsCollection.Color;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using U = UnityEngine;

namespace UnknownsCollection {
    internal static class UCArrays {
        /// <summary>Managed pixels as an Il2Cpp array of the engine's own type (same layout): one block copy.</summary>
        public static unsafe Il2CppStructArray<U.Color> ToIl2Cpp(this Color[] a) {
            if (a == null) return null;
            var d = new Il2CppStructArray<U.Color>(a.LongLength);
            // element 0 of an Il2Cpp array lies behind its header of four pointers
            fixed (Color* p = a) Buffer.MemoryCopy(p, (void*)(d.Pointer + 4 * IntPtr.Size), a.LongLength * sizeof(Color), a.LongLength * sizeof(Color));
            return d;
        }

        internal static Color SetAlpha(this Color c, float alpha) => new Color(c.r, c.g, c.b, alpha);
    }

    internal static class Mathf {
        public const float PI = (float)Math.PI;
        public const float Deg2Rad = (float)Math.PI / 180f;
        public const float Rad2Deg = 57.29578f;
        public const float Infinity = float.PositiveInfinity;
        public const float NegativeInfinity = float.NegativeInfinity;
        public const float Epsilon = float.Epsilon;

        internal const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

        public static float Sin(float f) => (float)Math.Sin(f);
        public static float Cos(float f) => (float)Math.Cos(f);
        public static float Tan(float f) => (float)Math.Tan(f);
        public static float Asin(float f) => (float)Math.Asin(f);
        public static float Acos(float f) => (float)Math.Acos(f);
        public static float Atan(float f) => (float)Math.Atan(f);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        [MethodImpl(Inline)] public static float Sqrt(float f) => (float)Math.Sqrt(f);
        public static float Pow(float f, float p) => (float)Math.Pow(f, p);
        public static float Exp(float p) => (float)Math.Exp(p);
        public static float Log(float f) => (float)Math.Log(f);
        public static float Log(float f, float p) => (float)Math.Log(f, p);
        public static float Log10(float f) => (float)Math.Log10(f);
        [MethodImpl(Inline)] public static float Ceil(float f) => (float)Math.Ceiling(f);
        [MethodImpl(Inline)] public static float Floor(float f) => (float)Math.Floor(f);
        [MethodImpl(Inline)] public static float Round(float f) => (float)Math.Round(f);
        [MethodImpl(Inline)] public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        [MethodImpl(Inline)] public static int FloorToInt(float f) => (int)Math.Floor(f);
        [MethodImpl(Inline)] public static int RoundToInt(float f) => (int)Math.Round(f);

        [MethodImpl(Inline)] public static float Abs(float f) => Math.Abs(f);
        [MethodImpl(Inline)] public static int Abs(int v) => Math.Abs(v);
        [MethodImpl(Inline)] public static float Min(float a, float b) => a < b ? a : b;
        [MethodImpl(Inline)] public static float Min(float a, float b, float c) => Min(Min(a, b), c);
        [MethodImpl(Inline)] public static float Min(float a, float b, float c, float d) => Min(Min(Min(a, b), c), d);
        [MethodImpl(Inline)] public static int Min(int a, int b) => a < b ? a : b;
        [MethodImpl(Inline)] public static int Min(int a, int b, int c) => Min(Min(a, b), c);
        [MethodImpl(Inline)] public static float Max(float a, float b) => a > b ? a : b;
        [MethodImpl(Inline)] public static float Max(float a, float b, float c) => Max(Max(a, b), c);
        [MethodImpl(Inline)] public static float Max(float a, float b, float c, float d) => Max(Max(Max(a, b), c), d);
        [MethodImpl(Inline)] public static int Max(int a, int b) => a > b ? a : b;
        [MethodImpl(Inline)] public static int Max(int a, int b, int c) => Max(Max(a, b), c);
        [MethodImpl(Inline)] public static float Sign(float f) => f >= 0f ? 1f : -1f;
        [MethodImpl(Inline)] public static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
        [MethodImpl(Inline)] public static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
        [MethodImpl(Inline)] public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        [MethodImpl(Inline)] public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        [MethodImpl(Inline)] public static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
        public static float InverseLerp(float a, float b, float v) => a != b ? Clamp01((v - a) / (b - a)) : 0f;

        public static float SmoothStep(float from, float to, float t) {
            t = Clamp01(t);
            t = -2f * t * t * t + 3f * t * t;
            return to * t + from * (1f - t);
        }

        public static float Repeat(float t, float length) => Clamp(t - Floor(t / length) * length, 0f, length);

        public static float PingPong(float t, float length) {
            t = Repeat(t, length * 2f);
            return length - Abs(t - length);
        }

        public static float DeltaAngle(float current, float target) {
            float d = Repeat(target - current, 360f);
            return d > 180f ? d - 360f : d;
        }

        public static float LerpAngle(float a, float b, float t) => a + DeltaAngle(a, b) * Clamp01(t);

        public static float MoveTowards(float current, float target, float maxDelta) =>
            Abs(target - current) <= maxDelta ? target : current + Sign(target - current) * maxDelta;

        public static bool Approximately(float a, float b) =>
            Abs(b - a) < Max(1e-6f * Max(Abs(a), Abs(b)), Epsilon * 8f);

        /// <summary>Lives in the engine, there is no managed formula for it.</summary>
        public static float PerlinNoise(float x, float y) => U.Mathf.PerlinNoise(x, y);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Vector2 : IEquatable<Vector2> {
        public float x, y;

        [MethodImpl(Mathf.Inline)] public Vector2(float x, float y) { this.x = x; this.y = y; }

        public static Vector2 zero => default;
        public static Vector2 one => new Vector2(1f, 1f);
        public static Vector2 up => new Vector2(0f, 1f);
        public static Vector2 down => new Vector2(0f, -1f);
        public static Vector2 left => new Vector2(-1f, 0f);
        public static Vector2 right => new Vector2(1f, 0f);

        public float sqrMagnitude { [MethodImpl(Mathf.Inline)] get => x * x + y * y; }
        public float magnitude { [MethodImpl(Mathf.Inline)] get => Mathf.Sqrt(x * x + y * y); }
        public Vector2 normalized { get { float m = magnitude; return m > 1e-5f ? new Vector2(x / m, y / m) : default; } }
        public void Normalize() => this = normalized;
        public void Set(float newX, float newY) { x = newX; y = newY; }

        [MethodImpl(Mathf.Inline)] public static float Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;
        [MethodImpl(Mathf.Inline)]
        public static float Distance(Vector2 a, Vector2 b) {
            float dx = a.x - b.x, dy = a.y - b.y;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }
        public static Vector2 Lerp(Vector2 a, Vector2 b, float t) {
            t = Mathf.Clamp01(t);
            return new Vector2(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);
        }
        public static Vector2 LerpUnclamped(Vector2 a, Vector2 b, float t) => new Vector2(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);
        public static Vector2 Min(Vector2 a, Vector2 b) => new Vector2(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y));
        public static Vector2 Max(Vector2 a, Vector2 b) => new Vector2(Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        public static Vector2 Scale(Vector2 a, Vector2 b) => new Vector2(a.x * b.x, a.y * b.y);
        public static Vector2 Perpendicular(Vector2 d) => new Vector2(-d.y, d.x);
        public static float Angle(Vector2 from, Vector2 to) {
            float d = Mathf.Sqrt(from.sqrMagnitude * to.sqrMagnitude);
            return d < 1e-15f ? 0f : Mathf.Acos(Mathf.Clamp(Dot(from, to) / d, -1f, 1f)) * Mathf.Rad2Deg;
        }
        public static float SignedAngle(Vector2 from, Vector2 to) => Angle(from, to) * Mathf.Sign(from.x * to.y - from.y * to.x);
        public static Vector2 ClampMagnitude(Vector2 v, float max) {
            float sq = v.sqrMagnitude;
            if (sq <= max * max) return v;
            float m = Mathf.Sqrt(sq);
            return new Vector2(v.x / m * max, v.y / m * max);
        }
        public static Vector2 MoveTowards(Vector2 current, Vector2 target, float maxDelta) {
            float dx = target.x - current.x, dy = target.y - current.y, sq = dx * dx + dy * dy;
            if (sq == 0f || (maxDelta >= 0f && sq <= maxDelta * maxDelta)) return target;
            float d = Mathf.Sqrt(sq);
            return new Vector2(current.x + dx / d * maxDelta, current.y + dy / d * maxDelta);
        }

        [MethodImpl(Mathf.Inline)] public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator +(Vector2 a, U.Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator +(U.Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator -(Vector2 a, U.Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator -(U.Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator *(Vector2 a, Vector2 b) => new Vector2(a.x * b.x, a.y * b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator *(Vector2 a, U.Vector2 b) => new Vector2(a.x * b.x, a.y * b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator *(U.Vector2 a, Vector2 b) => new Vector2(a.x * b.x, a.y * b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator /(Vector2 a, Vector2 b) => new Vector2(a.x / b.x, a.y / b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator /(Vector2 a, U.Vector2 b) => new Vector2(a.x / b.x, a.y / b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator /(U.Vector2 a, Vector2 b) => new Vector2(a.x / b.x, a.y / b.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator -(Vector2 a) => new Vector2(-a.x, -a.y);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator *(Vector2 a, float d) => new Vector2(a.x * d, a.y * d);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator *(float d, Vector2 a) => new Vector2(a.x * d, a.y * d);
        [MethodImpl(Mathf.Inline)] public static Vector2 operator /(Vector2 a, float d) => new Vector2(a.x / d, a.y / d);
        public static bool operator ==(Vector2 a, Vector2 b) { float dx = a.x - b.x, dy = a.y - b.y; return dx * dx + dy * dy < 9.99999944E-11f; }
        public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
        public static bool operator ==(Vector2 a, U.Vector2 b) { float dx = a.x - b.x, dy = a.y - b.y; return dx * dx + dy * dy < 9.99999944E-11f; }
        public static bool operator !=(Vector2 a, U.Vector2 b) => !(a == b);
        public static bool operator ==(U.Vector2 a, Vector2 b) { float dx = a.x - b.x, dy = a.y - b.y; return dx * dx + dy * dy < 9.99999944E-11f; }
        public static bool operator !=(U.Vector2 a, Vector2 b) => !(a == b);

        [MethodImpl(Mathf.Inline)] public static implicit operator U.Vector2(Vector2 v) => new U.Vector2 { x = v.x, y = v.y };
        [MethodImpl(Mathf.Inline)] public static implicit operator Vector2(U.Vector2 v) => new Vector2(v.x, v.y);
        [MethodImpl(Mathf.Inline)] public static implicit operator Vector2(U.Vector3 v) => new Vector2(v.x, v.y);
        [MethodImpl(Mathf.Inline)] public static implicit operator Vector2(Vector3 v) => new Vector2(v.x, v.y);
        [MethodImpl(Mathf.Inline)] public static implicit operator Vector3(Vector2 v) => new Vector3(v.x, v.y, 0f);
        [MethodImpl(Mathf.Inline)] public static implicit operator U.Vector3(Vector2 v) => new U.Vector3 { x = v.x, y = v.y };

        public bool Equals(Vector2 o) => x == o.x && y == o.y;
        public override bool Equals(object o) => o is Vector2 v && Equals(v);
        public override int GetHashCode() => x.GetHashCode() ^ (y.GetHashCode() << 2);
        public override string ToString() => ((U.Vector2)this).ToString();
        public string ToString(string format) => ((U.Vector2)this).ToString(format);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Vector3 : IEquatable<Vector3> {
        public float x, y, z;

        [MethodImpl(Mathf.Inline)] public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        [MethodImpl(Mathf.Inline)] public Vector3(float x, float y) { this.x = x; this.y = y; z = 0f; }

        public static Vector3 zero => default;
        public static Vector3 one => new Vector3(1f, 1f, 1f);
        public static Vector3 up => new Vector3(0f, 1f, 0f);
        public static Vector3 down => new Vector3(0f, -1f, 0f);
        public static Vector3 left => new Vector3(-1f, 0f, 0f);
        public static Vector3 right => new Vector3(1f, 0f, 0f);
        public static Vector3 forward => new Vector3(0f, 0f, 1f);
        public static Vector3 back => new Vector3(0f, 0f, -1f);

        public float this[int i] {
            get => i == 0 ? x : i == 1 ? y : i == 2 ? z : throw new IndexOutOfRangeException();
            set { if (i == 0) x = value; else if (i == 1) y = value; else if (i == 2) z = value; else throw new IndexOutOfRangeException(); }
        }

        public float sqrMagnitude { [MethodImpl(Mathf.Inline)] get => x * x + y * y + z * z; }
        public float magnitude { [MethodImpl(Mathf.Inline)] get => Mathf.Sqrt(x * x + y * y + z * z); }
        public Vector3 normalized { get { float m = magnitude; return m > 1e-5f ? new Vector3(x / m, y / m, z / m) : default; } }
        public void Normalize() => this = normalized;
        public static Vector3 Normalize(Vector3 v) => v.normalized;
        public void Set(float newX, float newY, float newZ) { x = newX; y = newY; z = newZ; }

        [MethodImpl(Mathf.Inline)] public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        [MethodImpl(Mathf.Inline)]
        public static float Distance(Vector3 a, Vector3 b) {
            float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => LerpUnclamped(a, b, Mathf.Clamp01(t));
        public static Vector3 LerpUnclamped(Vector3 a, Vector3 b, float t) =>
            new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
        public static Vector3 Min(Vector3 a, Vector3 b) => new Vector3(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Min(a.z, b.z));
        public static Vector3 Max(Vector3 a, Vector3 b) => new Vector3(Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y), Mathf.Max(a.z, b.z));
        public static Vector3 Scale(Vector3 a, Vector3 b) => new Vector3(a.x * b.x, a.y * b.y, a.z * b.z);
        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDelta) {
            float dx = target.x - current.x, dy = target.y - current.y, dz = target.z - current.z, sq = dx * dx + dy * dy + dz * dz;
            if (sq == 0f || (maxDelta >= 0f && sq <= maxDelta * maxDelta)) return target;
            float d = Mathf.Sqrt(sq);
            return new Vector3(current.x + dx / d * maxDelta, current.y + dy / d * maxDelta, current.z + dz / d * maxDelta);
        }

        [MethodImpl(Mathf.Inline)] public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator +(Vector3 a, U.Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator +(U.Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator -(Vector3 a, U.Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator -(U.Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator -(Vector3 a) => new Vector3(-a.x, -a.y, -a.z);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator *(Vector3 a, float d) => new Vector3(a.x * d, a.y * d, a.z * d);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator *(float d, Vector3 a) => new Vector3(a.x * d, a.y * d, a.z * d);
        [MethodImpl(Mathf.Inline)] public static Vector3 operator /(Vector3 a, float d) => new Vector3(a.x / d, a.y / d, a.z / d);
        public static bool operator ==(Vector3 a, Vector3 b) { float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z; return dx * dx + dy * dy + dz * dz < 9.99999944E-11f; }
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public static bool operator ==(Vector3 a, U.Vector3 b) { float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z; return dx * dx + dy * dy + dz * dz < 9.99999944E-11f; }
        public static bool operator !=(Vector3 a, U.Vector3 b) => !(a == b);
        public static bool operator ==(U.Vector3 a, Vector3 b) { float dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z; return dx * dx + dy * dy + dz * dz < 9.99999944E-11f; }
        public static bool operator !=(U.Vector3 a, Vector3 b) => !(a == b);

        [MethodImpl(Mathf.Inline)] public static implicit operator U.Vector3(Vector3 v) => new U.Vector3 { x = v.x, y = v.y, z = v.z };
        [MethodImpl(Mathf.Inline)] public static implicit operator Vector3(U.Vector3 v) => new Vector3(v.x, v.y, v.z);
        [MethodImpl(Mathf.Inline)] public static implicit operator Vector3(U.Vector2 v) => new Vector3(v.x, v.y, 0f);
        [MethodImpl(Mathf.Inline)] public static implicit operator U.Vector2(Vector3 v) => new U.Vector2 { x = v.x, y = v.y };

        public bool Equals(Vector3 o) => x == o.x && y == o.y && z == o.z;
        public override bool Equals(object o) => o is Vector3 v && Equals(v);
        public override int GetHashCode() => x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2);
        public override string ToString() => ((U.Vector3)this).ToString();
        public string ToString(string format) => ((U.Vector3)this).ToString(format);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Color : IEquatable<Color> {
        public float r, g, b, a;

        [MethodImpl(Mathf.Inline)] public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        [MethodImpl(Mathf.Inline)] public Color(float r, float g, float b) { this.r = r; this.g = g; this.b = b; a = 1f; }

        public static Color white => new Color(1f, 1f, 1f, 1f);
        public static Color black => new Color(0f, 0f, 0f, 1f);
        public static Color clear => default;
        public static Color red => new Color(1f, 0f, 0f, 1f);
        public static Color green => new Color(0f, 1f, 0f, 1f);
        public static Color blue => new Color(0f, 0f, 1f, 1f);
        public static Color yellow => new Color(1f, 0.92156863f, 0.015686275f, 1f);
        public static Color cyan => new Color(0f, 1f, 1f, 1f);
        public static Color magenta => new Color(1f, 0f, 1f, 1f);
        public static Color gray => new Color(0.5f, 0.5f, 0.5f, 1f);
        public static Color grey => gray;

        public float grayscale => 0.299f * r + 0.587f * g + 0.114f * b;
        public float maxColorComponent => Mathf.Max(Mathf.Max(r, g), b);

        public static Color Lerp(Color a, Color b, float t) => LerpUnclamped(a, b, Mathf.Clamp01(t));
        public static Color LerpUnclamped(Color a, Color b, float t) =>
            new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
        public static Color HSVToRGB(float h, float s, float v) => U.Color.HSVToRGB(h, s, v);
        public static void RGBToHSV(Color c, out float h, out float s, out float v) => U.Color.RGBToHSV(c, out h, out s, out v);

        [MethodImpl(Mathf.Inline)] public static Color operator +(Color a, Color b) => new Color(a.r + b.r, a.g + b.g, a.b + b.b, a.a + b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator +(Color a, U.Color b) => new Color(a.r + b.r, a.g + b.g, a.b + b.b, a.a + b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator +(U.Color a, Color b) => new Color(a.r + b.r, a.g + b.g, a.b + b.b, a.a + b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator -(Color a, Color b) => new Color(a.r - b.r, a.g - b.g, a.b - b.b, a.a - b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator -(Color a, U.Color b) => new Color(a.r - b.r, a.g - b.g, a.b - b.b, a.a - b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator -(U.Color a, Color b) => new Color(a.r - b.r, a.g - b.g, a.b - b.b, a.a - b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator *(Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator *(Color a, U.Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator *(U.Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);
        [MethodImpl(Mathf.Inline)] public static Color operator *(Color a, float d) => new Color(a.r * d, a.g * d, a.b * d, a.a * d);
        [MethodImpl(Mathf.Inline)] public static Color operator *(float d, Color a) => new Color(a.r * d, a.g * d, a.b * d, a.a * d);
        [MethodImpl(Mathf.Inline)] public static Color operator /(Color a, float d) => new Color(a.r / d, a.g / d, a.b / d, a.a / d);
        public static bool operator ==(Color a, Color b) { float dx = a.r - b.r, dy = a.g - b.g, dz = a.b - b.b, dw = a.a - b.a; return dx * dx + dy * dy + dz * dz + dw * dw < 9.99999944E-11f; }
        public static bool operator !=(Color a, Color b) => !(a == b);
        public static bool operator ==(Color a, U.Color b) { float dx = a.r - b.r, dy = a.g - b.g, dz = a.b - b.b, dw = a.a - b.a; return dx * dx + dy * dy + dz * dz + dw * dw < 9.99999944E-11f; }
        public static bool operator !=(Color a, U.Color b) => !(a == b);
        public static bool operator ==(U.Color a, Color b) { float dx = a.r - b.r, dy = a.g - b.g, dz = a.b - b.b, dw = a.a - b.a; return dx * dx + dy * dy + dz * dz + dw * dw < 9.99999944E-11f; }
        public static bool operator !=(U.Color a, Color b) => !(a == b);

        [MethodImpl(Mathf.Inline)] public static implicit operator U.Color(Color c) => new U.Color { r = c.r, g = c.g, b = c.b, a = c.a };
        [MethodImpl(Mathf.Inline)] public static implicit operator Color(U.Color c) => new Color(c.r, c.g, c.b, c.a);
        [MethodImpl(Mathf.Inline)] public static implicit operator U.Vector4(Color c) => new U.Vector4 { x = c.r, y = c.g, z = c.b, w = c.a };
        [MethodImpl(Mathf.Inline)] public static implicit operator Color(U.Vector4 v) => new Color(v.x, v.y, v.z, v.w);
        [MethodImpl(Mathf.Inline)] public static implicit operator Color(U.Color32 c) => new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
        public static implicit operator U.Color32(Color c) => new U.Color32 { r = Byte(c.r), g = Byte(c.g), b = Byte(c.b), a = Byte(c.a) };
        private static byte Byte(float v) => (byte)Math.Round(Mathf.Clamp01(v) * 255f);

        public bool Equals(Color o) => r == o.r && g == o.g && b == o.b && a == o.a;
        public override bool Equals(object o) => o is Color c && Equals(c);
        public override int GetHashCode() => r.GetHashCode() ^ (g.GetHashCode() << 2) ^ (b.GetHashCode() >> 2) ^ (a.GetHashCode() >> 1);
        public override string ToString() => ((U.Color)this).ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Quaternion : IEquatable<Quaternion> {
        public float x, y, z, w;

        [MethodImpl(Mathf.Inline)] public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }

        public static Quaternion identity => new Quaternion(0f, 0f, 0f, 1f);

        /// <summary>Degrees, Unity's order: around Z, then X, then Y.</summary>
        public static Quaternion Euler(float x, float y, float z) {
            const float half = Mathf.Deg2Rad * 0.5f;
            float sx = 0f, cx = 1f, sy = 0f, cy = 1f, sz = 0f, cz = 1f;
            if (x != 0f) { sx = Mathf.Sin(x * half); cx = Mathf.Cos(x * half); }
            if (y != 0f) { sy = Mathf.Sin(y * half); cy = Mathf.Cos(y * half); }
            if (z != 0f) { sz = Mathf.Sin(z * half); cz = Mathf.Cos(z * half); }
            return new Quaternion(cy * sx * cz + sy * cx * sz, sy * cx * cz - cy * sx * sz, cy * cx * sz - sy * sx * cz, cy * cx * cz + sy * sx * sz);
        }
        public static Quaternion Euler(Vector3 e) => Euler(e.x, e.y, e.z);

        public static Quaternion AngleAxis(float angle, Vector3 axis) {
            float m = axis.magnitude;
            if (m <= 1e-6f) return identity;
            float h = angle * Mathf.Deg2Rad * 0.5f, s = Mathf.Sin(h) / m;
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, Mathf.Cos(h));
        }

        // Rare in this mod: the engine does these.
        public static Quaternion LookRotation(Vector3 forward) => U.Quaternion.LookRotation(forward);
        public static Quaternion LookRotation(Vector3 forward, Vector3 up) => U.Quaternion.LookRotation(forward, up);
        public static Quaternion Lerp(Quaternion a, Quaternion b, float t) => U.Quaternion.Lerp(a, b, t);
        public static Quaternion Slerp(Quaternion a, Quaternion b, float t) => U.Quaternion.Slerp(a, b, t);
        public static Quaternion Inverse(Quaternion q) => U.Quaternion.Inverse(q);
        public Vector3 eulerAngles => ((U.Quaternion)this).eulerAngles;

        public static float Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

        public static Quaternion operator *(Quaternion a, Quaternion b) => new Quaternion(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);

        public static Vector3 operator *(Quaternion q, Vector3 p) {
            float x2 = q.x * 2f, y2 = q.y * 2f, z2 = q.z * 2f;
            float xx = q.x * x2, yy = q.y * y2, zz = q.z * z2, xy = q.x * y2, xz = q.x * z2, yz = q.y * z2;
            float wx = q.w * x2, wy = q.w * y2, wz = q.w * z2;
            return new Vector3(
                (1f - (yy + zz)) * p.x + (xy - wz) * p.y + (xz + wy) * p.z,
                (xy + wz) * p.x + (1f - (xx + zz)) * p.y + (yz - wx) * p.z,
                (xz - wy) * p.x + (yz + wx) * p.y + (1f - (xx + yy)) * p.z);
        }

        public static bool operator ==(Quaternion a, Quaternion b) => Dot(a, b) > 0.999999f;
        public static bool operator !=(Quaternion a, Quaternion b) => !(a == b);

        [MethodImpl(Mathf.Inline)] public static implicit operator U.Quaternion(Quaternion q) => new U.Quaternion { x = q.x, y = q.y, z = q.z, w = q.w };
        [MethodImpl(Mathf.Inline)] public static implicit operator Quaternion(U.Quaternion q) => new Quaternion(q.x, q.y, q.z, q.w);

        public bool Equals(Quaternion o) => x == o.x && y == o.y && z == o.z && w == o.w;
        public override bool Equals(object o) => o is Quaternion q && Equals(q);
        public override int GetHashCode() => x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2) ^ (w.GetHashCode() >> 1);
        public override string ToString() => ((U.Quaternion)this).ToString();
    }
}
