using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Noobietoria.Game;

/// <summary>
/// Nhân vật Pauly: GLB chỉ có xương, toàn bộ animation viết bằng code (chuyển từ character.js).
/// Gốc node nằm ở tâm nhân vật, cao 2 đơn vị, mặt hướng +Z.
/// </summary>
public partial class Pauly : Node3D
{
    public readonly record struct State(float Speed = 0, bool OnGround = false, float Vy = 0, bool Crouching = false,
        bool Moving = false, bool Climbing = false, bool Swimming = false, bool Sitting = false);

    private const float Height = 2, Pi = MathF.PI, Tau = MathF.PI * 2;

    // ---------- kênh pose ----------
    private enum C { dy, rx, ry, rz, tx, ty, tz, hx, hy, hz, aRa, aRs, aRe, aLa, aLs, aLe, hRs, hRa, hRk, hLs, hLa, hLk }
    private const int N = 22;

    private sealed class Pose
    {
        public readonly float[] V = new float[N];
        public readonly bool[] Set = new bool[N];
        public float this[C c]
        {
            get => V[(int)c];
            set { V[(int)c] = value; Set[(int)c] = true; }
        }
        public void Neutral()
        {
            Array.Clear(V);
            Array.Clear(Set);
            V[(int)C.aRa] = V[(int)C.aLa] = 1.25f;
            V[(int)C.aRe] = V[(int)C.aLe] = .08f;
        }
    }

    private static float Sin(float x) => MathF.Sin(x);
    private static float Cos(float x) => MathF.Cos(x);
    private static float Max0(float x) => MathF.Max(0, x);
    private static float Sm(float x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);
    private static float Env(float t, float d, float i, float o) => Sm(t / i) * Sm((d - t) / o);
    private static float Wrap(float a) => a - Tau * MathF.Round(a / Tau);

    // Áp một cặp kênh phải/trái cùng giá trị.
    private static void Arms(Pose p, float a, float s, float e) { p[C.aRa] = p[C.aLa] = a; p[C.aRs] = p[C.aLs] = s; p[C.aRe] = p[C.aLe] = e; }
    private static void Legs(Pose p, float s, float k, float a) { p[C.hRs] = p[C.hLs] = s; p[C.hRk] = p[C.hLk] = k; p[C.hRa] = p[C.hLa] = a; }

    // ---------- thư viện clip ----------
    private static void Clip(string name, Pose p, float t, float ph, float d)
    {
        float s, co, e, q;
        switch (name)
        {
            case "idle":
            {
                float b = Sin(t * 2.1f), shift = Sin(t * .55f), look = Sin(t * .35f) * Max0(Sin(t * .17f));
                p[C.dy] = b * .006f; p[C.rz] = shift * .012f; p[C.tx] = b * .02f; p[C.tz] = -shift * .02f;
                p[C.hy] = look * .5f; p[C.hx] = Sin(t * .8f) * .03f + Max0(look) * .05f;
                p[C.aRa] = p[C.aLa] = 1.25f + b * .025f;
                p[C.aRs] = Sin(t * 1.1f) * .03f; p[C.aLs] = -Sin(t * 1.1f) * .03f;
                p[C.aRe] = p[C.aLe] = .1f + b * .03f;
                p[C.hRa] = .03f + shift * .01f; p[C.hLa] = .03f - shift * .01f;
                break;
            }
            case "walk":
                s = Sin(ph); co = Cos(ph);
                p[C.dy] = -MathF.Abs(s) * .02f + .02f; p[C.tx] = .05f; p[C.ty] = s * .14f; p[C.tz] = co * .02f; p[C.hy] = -s * .1f; p[C.hx] = -.04f;
                p[C.hRs] = s * .55f; p[C.hLs] = -s * .55f; p[C.hRk] = Max0(-co) * .7f + .05f; p[C.hLk] = Max0(co) * .7f + .05f; p[C.hRa] = p[C.hLa] = .03f;
                p[C.aRs] = -s * .55f; p[C.aLs] = s * .55f; p[C.aRe] = .15f + Max0(-s) * .3f; p[C.aLe] = .15f + Max0(s) * .3f;
                break;
            case "run":
                s = Sin(ph); co = Cos(ph);
                p[C.dy] = MathF.Abs(co) * .07f - .04f; p[C.tx] = .22f; p[C.ty] = s * .3f; p[C.tz] = s * .04f; p[C.hy] = -s * .2f; p[C.hx] = -.14f; p[C.rz] = s * .02f;
                p[C.hRs] = s * .95f; p[C.hLs] = -s * .95f; p[C.hRk] = Max0(co) * 1.5f + .2f; p[C.hLk] = Max0(-co) * 1.5f + .2f; p[C.hRa] = p[C.hLa] = .02f;
                p[C.aRa] = p[C.aLa] = 1.15f; p[C.aRs] = -s; p[C.aLs] = s; p[C.aRe] = 1.25f + Max0(-s) * .35f; p[C.aLe] = 1.25f + Max0(s) * .35f;
                break;
            case "jump":
                p[C.dy] = .03f; p[C.tx] = -.08f; p[C.hx] = -.18f; p[C.hRs] = .9f; p[C.hRk] = 1.1f; p[C.hRa] = .1f; p[C.hLs] = -.25f; p[C.hLk] = .5f; p[C.hLa] = .12f;
                Arms(p, .75f, 2.9f, .25f);
                break;
            case "fall":
                q = Sin(t * 14);
                p[C.tx] = .1f + q * .02f; p[C.hx] = -.12f; p[C.hRs] = .35f + q * .1f; p[C.hLs] = .1f - q * .1f; p[C.hRk] = .6f; p[C.hLk] = .5f; p[C.hRa] = p[C.hLa] = .18f;
                p[C.aRa] = .55f + q * .1f; p[C.aLa] = .55f - q * .1f; p[C.aRs] = 2.5f + q * .2f; p[C.aLs] = 2.5f - q * .2f; p[C.aRe] = p[C.aLe] = .3f;
                break;
            case "land":
                e = MathF.Pow(Max0(Sin(Math.Clamp(t / d, 0, 1) * Pi)), .8f);
                p[C.dy] = -.3f * e; p[C.tx] = .45f * e; p[C.hx] = -.2f * e; Legs(p, .95f * e, 1.7f * e, .15f * e);
                p[C.aRs] = p[C.aLs] = .9f * e; p[C.aRa] = p[C.aLa] = 1.1f; p[C.aRe] = p[C.aLe] = .4f;
                break;
            case "crouch":
                p[C.dy] = -.33f + Sin(t * 2) * .005f; p[C.tx] = .5f; p[C.hx] = -.4f; Legs(p, 1.15f, 2.1f, .12f); Arms(p, 1.2f, .7f, .6f);
                break;
            case "crouchWalk":
                s = Sin(ph); co = Cos(ph);
                p[C.dy] = -.3f; p[C.tx] = .45f; p[C.ty] = s * .1f; p[C.hx] = -.35f;
                p[C.hRs] = .95f + s * .45f; p[C.hLs] = .95f - s * .45f; p[C.hRk] = 1.9f + co * .35f; p[C.hLk] = 1.9f - co * .35f; p[C.hRa] = p[C.hLa] = .12f;
                p[C.aRa] = p[C.aLa] = 1.2f; p[C.aRs] = .6f - s * .35f; p[C.aLs] = .6f + s * .35f; p[C.aRe] = p[C.aLe] = .6f;
                break;
            case "wave":
                p[C.aRa] = .72f + Sin(t * 9) * .3f; p[C.aRs] = 2.1f; p[C.aRe] = .45f + Sin(t * 9) * .1f; p[C.hz] = -.1f; p[C.hx] = -.04f; p[C.tz] = .04f; p[C.rz] = -.02f;
                break;
            case "point":
                p[C.aRa] = 1.57f; p[C.aRs] = 1.55f; p[C.aRe] = 0; p[C.tx] = .04f; p[C.ty] = -.2f; p[C.hy] = -.15f; p[C.hx] = -.05f;
                break;
            case "cheer":
            {
                float j = MathF.Abs(Sin(t * 6)), w = Sin(t * 12) * .12f;
                p[C.dy] = j * .14f - .03f; p[C.tx] = -.08f; p[C.hx] = -.28f; Legs(p, .2f, .4f + (1 - j) * .5f, .2f);
                p[C.aRa] = .75f + w; p[C.aLa] = .75f - w; p[C.aRs] = p[C.aLs] = 2.9f; p[C.aRe] = p[C.aLe] = .2f;
                break;
            }
            case "laugh":
                q = Sin(t * 17);
                p[C.dy] = -.02f + q * .012f; p[C.tx] = -.14f + q * .08f; p[C.hx] = -.5f + q * .12f; Arms(p, 1, .9f, 1.5f); Legs(p, .1f, .25f, 0);
                break;
            case "clap":
                q = (Sin(t * 11) + 1) / 2;
                p[C.tx] = .04f; p[C.hx] = .05f; Arms(p, 1.35f + q * .55f, 1.35f, .9f);
                break;
            case "think":
                p[C.tx] = .05f; p[C.hx] = .12f; p[C.hy] = .35f + Sin(t * .8f) * .05f; p[C.hz] = .1f;
                p[C.aLa] = 1; p[C.aLs] = .6f; p[C.aLe] = 1.7f; p[C.aRa] = 1.4f; p[C.aRs] = .9f; p[C.aRe] = 2.2f;
                break;
            case "dance1":
            {
                s = Sin(t * 5); var s2 = Sin(t * 10);
                p[C.dy] = MathF.Abs(s2) * .06f - .04f; p[C.rz] = s * .1f; p[C.ty] = s * .35f; p[C.tz] = -s * .1f; p[C.hy] = -s * .25f; p[C.hz] = s * .1f;
                p[C.hRk] = .5f + Max0(s) * .5f; p[C.hLk] = .5f + Max0(-s) * .5f; p[C.hRs] = p[C.hLs] = .15f; p[C.hRa] = .12f + s * .08f; p[C.hLa] = .12f - s * .08f;
                p[C.aRa] = .95f + s * .15f; p[C.aLa] = .95f - s * .15f; p[C.aRs] = 2.3f + s * .6f; p[C.aLs] = 2.3f - s * .6f; p[C.aRe] = p[C.aLe] = 1;
                break;
            }
            case "dance2":
            {
                var side = Sin(t * Pi) >= 0 ? 1f : -1f; s = Sin(t * 8);
                p[C.dy] = MathF.Abs(s) * .05f - .04f; p[C.rz] = side * .07f; p[C.ty] = side * .3f; p[C.hy] = -side * .25f; p[C.hz] = -side * .12f; p[C.tz] = side * .06f;
                p[C.hRk] = .5f + Max0(s) * .3f; p[C.hLk] = .5f + Max0(-s) * .3f; p[C.hRs] = p[C.hLs] = .2f; p[C.hRa] = p[C.hLa] = .2f;
                var right = side > 0 ? (.95f, 2.6f, .15f) : (1f, .1f, 1.8f);
                var left = side > 0 ? (1f, .1f, 1.8f) : (.95f, 2.6f, .15f);
                p[C.aRa] = right.Item1; p[C.aRs] = right.Item2 + s * .1f; p[C.aRe] = right.Item3;
                p[C.aLa] = left.Item1; p[C.aLs] = left.Item2 + s * .1f; p[C.aLe] = left.Item3;
                break;
            }
            case "dance3":
                s = Sin(t * 8);
                p[C.ry] = t * 5; p[C.dy] = MathF.Abs(s) * .06f - .03f; p[C.tx] = .05f; p[C.hRk] = p[C.hLk] = .6f; p[C.hRs] = .15f; p[C.hLs] = -.1f; p[C.hRa] = p[C.hLa] = .15f;
                Arms(p, .1f + s * .08f, 0, .1f);
                break;
            case "sleep":
                q = Sin(t * 1.4f);
                p[C.rx] = -1.5708f; p[C.dy] = -.78f + q * .005f; p[C.tx] = q * .02f; p[C.hx] = .1f; Arms(p, 1.1f, .2f, .3f); Legs(p, 0, .05f, .12f);
                break;
            case "bow":
                e = Env(t, d, .55f, .6f);
                p[C.tx] = 1.05f * e; p[C.hx] = .2f * e; p[C.dy] = -.04f * e; Arms(p, 1.25f, .45f * e, .2f); p[C.hRs] = p[C.hLs] = -.12f * e;
                break;
            case "salute":
                e = Env(t, d, .2f, .25f);
                p[C.aRa] = .75f * e + 1.25f * (1 - e); p[C.aRs] = 2.3f * e; p[C.aRe] = 2.35f * e + .08f * (1 - e); p[C.tx] = p[C.hx] = -.05f * e;
                break;
            case "shrug":
                e = Env(t, d, .2f, .25f);
                Arms(p, 1.2f - .25f * e, .5f * e, .08f + 1.4f * e); p[C.hz] = .18f * e; p[C.hx] = -.05f * e; p[C.dy] = .015f * e;
                break;
            case "hurt":
                e = MathF.Exp(-t * 7) * MathF.Min(1, t * 40);
                p[C.tx] = -.4f * e; p[C.hx] = -.5f * e; p[C.dy] = -.05f * e; Arms(p, 1.25f - .7f * e, .9f * e, .3f);
                break;
            case "attack" or "punch":
            {
                var u = Math.Clamp(t / d, 0, 1);
                var w = u < .3f ? -Sm(u / .3f) : u < .5f ? -1 + 2 * Sm((u - .3f) / .2f) : 1 - Sm((u - .5f) / .5f);
                float r = Max0(w), wind = Max0(-w);
                p[C.ty] = wind * .5f - r * .55f; p[C.tx] = .12f * r; p[C.hy] = wind * .2f - r * .2f;
                p[C.aRa] = 1.25f + .3f * r; p[C.aRs] = -.8f * wind + 1.55f * r; p[C.aRe] = 2.2f * wind + .05f * r + .1f;
                p[C.aLa] = 1.1f; p[C.aLs] = .5f; p[C.aLe] = 1.7f; p[C.hRs] = .1f * wind - .2f * r; p[C.hLs] = .3f * r;
                break;
            }
            case "swing":
            {
                var u = Math.Clamp(t / d, 0, 1);
                var a = u < .35f ? Sm(u / .35f) : 1;
                var down = u < .35f ? 0 : Sm((u - .35f) / .25f);
                var back = u > .6f ? Sm((u - .6f) / .4f) : 0;
                var raise = a * (1 - down);
                p[C.tx] = -.1f * raise + .45f * down * (1 - back); p[C.ty] = -.25f * down * (1 - back); p[C.aRa] = 1.2f;
                p[C.aRs] = 3 * raise + .9f * down * (1 - back) + .15f * back; p[C.aRe] = .5f * raise + .1f; p[C.hx] = -.1f * raise;
                break;
            }
            case "climb":
                s = Sin(ph * 1.6f);
                p[C.tx] = .06f; p[C.hx] = -.22f; p[C.dy] = MathF.Abs(s) * .015f;
                p[C.aRa] = p[C.aLa] = .85f;
                p[C.aRs] = 2.75f + s * .35f; p[C.aLs] = 2.75f - s * .35f; p[C.aRe] = p[C.aLe] = .25f;
                p[C.hRs] = s * .45f; p[C.hLs] = -s * .45f; p[C.hRk] = .85f + Max0(s) * .35f; p[C.hLk] = .85f + Max0(-s) * .35f;
                p[C.hRa] = p[C.hLa] = .15f;
                break;
            case "swim":
                s = Sin(ph * 1.4f); q = Sin(ph * 2.8f);
                p[C.rx] = 1.38f; p[C.dy] = -.12f + q * .02f; p[C.hx] = -.55f; p[C.tx] = .1f;
                p[C.aRa] = 1.1f; p[C.aLa] = 1.1f;
                p[C.aRs] = 2.6f + s * 1.1f; p[C.aLs] = 2.6f - s * 1.1f; p[C.aRe] = .45f + Max0(s) * .5f; p[C.aLe] = .45f + Max0(-s) * .5f;
                p[C.hRs] = .2f + q * .3f; p[C.hLs] = .2f - q * .3f; p[C.hRk] = .3f + Max0(q) * .2f; p[C.hLk] = .3f + Max0(-q) * .2f;
                p[C.hRa] = p[C.hLa] = .1f;
                break;
            case "sit":
                p[C.dy] = -.46f + Sin(t * 2) * .004f; p[C.tx] = .06f; p[C.hx] = -.02f;
                p[C.hRs] = p[C.hLs] = 1.45f; p[C.hRk] = p[C.hLk] = 1.35f; p[C.hRa] = p[C.hLa] = .14f;
                p[C.aRa] = p[C.aLa] = 1.25f; p[C.aRs] = p[C.aLs] = .82f; p[C.aRe] = p[C.aLe] = .55f;
                break;
            case "dead":
            {
                float u = Sm(t / .7f), k = 1 - MathF.Exp(-t * 6);
                p[C.rx] = -1.5708f * u; p[C.dy] = -.78f * u; p[C.tx] = -.1f * k; p[C.hx] = .25f * k; p[C.hy] = .4f * k;
                p[C.aRa] = .5f + .5f * u; p[C.aLa] = .9f + .4f * u; p[C.aRs] = .9f * k; p[C.aLs] = -.4f * k; p[C.aRe] = .4f; p[C.aLe] = .3f;
                p[C.hRs] = .1f * k; p[C.hLs] = -.2f * k; p[C.hRk] = .3f; p[C.hLk] = .1f; p[C.hRa] = .3f * k; p[C.hLa] = .25f * k;
                break;
            }
        }
    }

    // thời lượng: Infinity = lặp đến khi dừng
    private static readonly Dictionary<string, float> Emotes = new()
    {
        ["wave"] = float.PositiveInfinity, ["point"] = float.PositiveInfinity, ["cheer"] = float.PositiveInfinity,
        ["laugh"] = float.PositiveInfinity, ["clap"] = float.PositiveInfinity, ["think"] = float.PositiveInfinity,
        ["dance1"] = float.PositiveInfinity, ["dance2"] = float.PositiveInfinity, ["dance3"] = float.PositiveInfinity,
        ["sleep"] = float.PositiveInfinity, ["bow"] = 2.4f, ["salute"] = 1.8f, ["shrug"] = 1.6f, ["hurt"] = .6f,
        ["attack"] = .55f, ["punch"] = .55f, ["swing"] = .8f, ["dead"] = float.PositiveInfinity,
    };
    public static bool IsEmote(string name) => Emotes.ContainsKey(name);
    private static readonly string[] Lower = { "dy", "hRs", "hRa", "hRk", "hLs", "hLa", "hLk" };
    private static readonly C[] Stride = { C.hRs, C.hLs, C.aRs, C.aLs, C.ty, C.hRk, C.hLk };

    // ---------- dựng mô hình ----------
    private readonly Node3D _rig = new();
    private Skeleton3D _skeleton = null!;
    private Quaternion[] _rest = null!;
    private string[] _bones = null!;
    private readonly List<StandardMaterial3D> _skin = new();

    public Pauly()
    {
        AddChild(_rig);
        var model = GD.Load<PackedScene>("res://Characters/pauly.glb").Instantiate<Node3D>();
        _rig.AddChild(model);
        _skeleton = model.FindChildren("*", nameof(Skeleton3D), true, false).Cast<Skeleton3D>().First();
        var count = _skeleton.GetBoneCount();
        _rest = Enumerable.Range(0, count).Select(i => _skeleton.GetBoneRest(i).Basis.GetRotationQuaternion()).ToArray();
        // "Bone.001" hay "Bone_001" đều về "Bone001".
        _bones = Enumerable.Range(0, count).Select(i => _skeleton.GetBoneName(i).Replace(".", "").Replace("_", "")).ToArray();

        foreach (var mesh in model.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>())
        {
            for (var i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
            {
                if (mesh.Mesh.SurfaceGetMaterial(i) is not StandardMaterial3D source) continue;
                var copy = (StandardMaterial3D)source.Duplicate();
                mesh.SetSurfaceOverrideMaterial(i, copy);
                // Vật liệu sáng màu là da; vật liệu tối (mắt, miệng) giữ nguyên.
                if (source.AlbedoColor.V > .25f) _skin.Add(copy);
            }
        }
        FitHeight(model);
        BuildOutfit(model);
        _out.Neutral();
        Apply(_out.V);
    }

    /// <summary>
    /// Đo đỉnh sau khi áp xương (AABB gốc của mesh không tính skinning nên sai),
    /// rồi thu về đúng chiều cao và đặt tâm vào gốc.
    /// </summary>
    private void FitHeight(Node3D model)
    {
        var toModel = Transform3D.Identity;
        for (Node3D n = _skeleton; n != model; n = n.GetParent<Node3D>()) toModel = n.Transform * toModel;

        Vector3 min = Vector3.One * 1e9f, max = -min;
        foreach (var mesh in model.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>())
        {
            var skin = mesh.Skin;
            var binds = new Transform3D[skin.GetBindCount()];
            for (var i = 0; i < binds.Length; i++)
            {
                var bone = skin.GetBindBone(i);
                if (bone < 0) bone = _skeleton.FindBone(skin.GetBindName(i));
                binds[i] = toModel * _skeleton.GetBoneGlobalRest(bone) * skin.GetBindPose(i);
            }
            for (var surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            {
                var arrays = mesh.Mesh.SurfaceGetArrays(surface);
                var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                var per = bones.Length / vertices.Length;
                for (var v = 0; v < vertices.Length; v++)
                {
                    var p = Vector3.Zero;
                    for (var j = v * per; j < (v + 1) * per; j++)
                        if (weights[j] > 0) p += binds[bones[j]] * vertices[v] * weights[j];
                    min = min.Min(p);
                    max = max.Max(p);
                }
            }
        }
        var k = Height / (max.Y - min.Y);
        model.Scale = Vector3.One * k;
        model.Position = new Vector3(-(min.X + max.X) / 2 * k, -Height / 2 - min.Y * k, -(min.Z + max.Z) / 2 * k);
        _model = model;
        _fitK = k;
        _fitPos = model.Position;
    }

    private static float ParseScale(string? text) =>
        float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 1f;

    /// <summary>Chỉnh tỉ lệ cơ thể (chiều cao, bề ngang), mỗi số từ 0.80 đến 1.15. Chỉ đổi hình dáng, hộp va chạm giữ nguyên.</summary>
    public void SetBodyScale(float height, float width)
    {
        height = Math.Clamp(height, 0.80f, 1.15f);
        width = Math.Clamp(width, 0.80f, 1.15f);
        if (_model == null) return;
        _model.Scale = new Vector3(_fitK * width, _fitK * height, _fitK * width);
        _model.Position = new Vector3(_fitPos.X * width, _fitPos.Y, _fitPos.Z * width);
    }

    public void SetSkin(string hex)
    {
        var color = Color.FromString(hex, new Color("#f2c9a0"));
        foreach (var material in _skin) material.AlbedoColor = color;
        _bodyMat.SetShaderParameter("skin_color", color);
    }

    // ---------- trang phục, khuôn mặt và tóc ----------
    // GLB chỉ là mô hình da trơn. Quần áo được vẽ bằng shader dựa trên toạ độ pose gốc (CUSTOM0)
    // lưu trên chính mesh cơ thể -> ôm sát tuyệt đối, không xuyên mesh, không hộp vuông, đi mượt theo xương.
    private static readonly Color DefaultShirt = new("e2714d");
    private static readonly Color DefaultDress = new("b06ad4");
    private static readonly Color DefaultPants = new("2f5d8c");
    private static readonly Color DefaultShorts = new("4a7fb5");
    private static readonly Color DefaultShoe = new("3a3538");
    private static readonly Color DefaultBoot = new("e0b030");
    private static readonly Color FaceColor = new("33261f");
    private static readonly Color HairColor = new("4a3222");

    private const string BodyShaderCode = """
        shader_type spatial;
        render_mode cull_back;

        uniform vec4 skin_color : source_color = vec4(0.95, 0.79, 0.63, 1.0);
        uniform vec4 shirt_color : source_color = vec4(0.89, 0.44, 0.30, 1.0);
        uniform vec4 pants_color : source_color = vec4(0.18, 0.36, 0.55, 1.0);
        uniform vec4 shoe_color : source_color = vec4(0.23, 0.21, 0.22, 1.0);

        uniform bool has_shirt_tex = false;
        uniform bool has_pants_tex = false;
        uniform sampler2D shirt_tex : source_color, filter_linear_mipmap;
        uniform sampler2D pants_tex : source_color, filter_linear_mipmap;

        // Các mốc theo toạ độ pose gốc (Skeleton/Armature space) của pauly.glb:
        // Đầu: Y ~ [1.66, 2.85], Thân: |x| < 0.55, Y ~ [0.35, 1.72], Tay T-pose: |x| ~ [0.55, 2.65], Chân: Y ~ [-2.66, 0.45]
        uniform float waist_y = 0.42;
        uniform float shirt_bottom_y = 0.30;
        uniform float pants_end_y = -2.02;
        uniform float sleeve_end_x = 1.92;
        uniform float shoe_top_y = -2.18;
        uniform float sole_top_y = -2.50;
        uniform bool is_dress = false;
        uniform bool is_boot = false;

        varying vec3 rest_pos;

        void vertex() {
            rest_pos = CUSTOM0.xyz;
        }

        void fragment() {
            vec3 p = rest_pos;
            float ax = abs(p.x);
            vec3 col = skin_color.rgb;
            float rough = 0.78;

            // Cổ áo tròn phía trước (khoét nhẹ ở ngực trên)
            float collar_cut = smoothstep(0.05, 0.35, p.z) * max(0.0, 1.0 - ax / 0.36) * 0.22;
            float neck_line = 1.66 - collar_cut;

            // 1. Giày / ủng (ưu tiên thấp nhất trên bàn chân)
            float shoe_mask = 1.0 - smoothstep(shoe_top_y - 0.04, shoe_top_y + 0.04, p.y);
            if (shoe_mask > 0.001) {
                vec3 sc = shoe_color.rgb;
                if (!is_boot) {
                    float sole = 1.0 - smoothstep(sole_top_y - 0.03, sole_top_y + 0.03, p.y);
                    sc = mix(sc, vec3(0.92, 0.90, 0.87), sole);
                }
                col = mix(col, sc, shoe_mask);
                rough = mix(rough, is_boot ? 0.35 : 0.62, shoe_mask);
            }

            // 2. Quần / quần đùi
            float in_pants_y = smoothstep(pants_end_y - 0.04, pants_end_y + 0.04, p.y)
                             * (1.0 - smoothstep(waist_y - 0.03, waist_y + 0.05, p.y));
            float pants_mask = in_pants_y * (1.0 - shoe_mask);
            if (pants_mask > 0.001) {
                vec3 pc = pants_color.rgb;
                if (has_pants_tex) {
                    vec2 uv = vec2(clamp((p.x + 0.88) / 1.76, 0.0, 1.0), clamp((waist_y - p.y) / 2.5, 0.0, 1.0));
                    vec4 tx = texture(pants_tex, uv);
                    pc = mix(pc, tx.rgb, tx.a);
                }
                col = mix(col, pc, pants_mask);
                rough = mix(rough, 0.86, pants_mask);
            }

            // 3. Áo / váy + tay áo
            float torso_top = (1.0 - smoothstep(neck_line - 0.03, neck_line + 0.03, p.y));
            float torso_bottom = smoothstep(shirt_bottom_y - 0.04, shirt_bottom_y + 0.04, p.y);
            float on_torso = (1.0 - smoothstep(0.56, 0.64, ax)) * torso_top * torso_bottom;
            // Phần váy xoè xuống dưới eo
            float on_skirt = is_dress ? smoothstep(shirt_bottom_y - 0.04, shirt_bottom_y + 0.04, p.y)
                                      * (1.0 - smoothstep(waist_y - 0.02, waist_y + 0.04, p.y)) : 0.0;
            // Tay áo: chỉ áp cho phần cánh tay (p.y > 0.82 và |x| từ 0.50 đến sleeve_end_x)
            float on_sleeve = smoothstep(0.48, 0.54, ax)
                            * (1.0 - smoothstep(sleeve_end_x - 0.05, sleeve_end_x + 0.05, ax))
                            * smoothstep(0.80, 0.88, p.y);
            float shirt_mask = clamp(max(max(on_torso, on_skirt), on_sleeve), 0.0, 1.0);
            if (shirt_mask > 0.001) {
                vec3 sc = shirt_color.rgb;
                if (has_shirt_tex) {
                    vec2 uv = vec2(clamp((p.x + 1.2) / 2.4, 0.0, 1.0), clamp((1.72 - p.y) / 1.5, 0.0, 1.0));
                    vec4 tx = texture(shirt_tex, uv);
                    sc = mix(sc, tx.rgb, tx.a);
                }
                col = mix(col, sc, shirt_mask);
                rough = mix(rough, 0.84, shirt_mask);
            }

            ALBEDO = col;
            ROUGHNESS = rough;
        }
        """;

    private readonly ShaderMaterial _bodyMat = new() { Shader = new Shader { Code = BodyShaderCode } };
    private readonly StandardMaterial3D _faceMat = new() { Roughness = .45f, AlbedoColor = FaceColor };
    private readonly StandardMaterial3D _hairMat = new() { Roughness = .78f, AlbedoColor = HairColor };
    private readonly StandardMaterial3D _accMat = new() { Roughness = .55f, AlbedoColor = new Color("d94e4e") };
    private readonly List<MeshInstance3D> _eyes = new();
    private Node3D? _hairShort, _hairLong, _accCap, _accCatEars, _accGlasses;
    private float _outfitSeq;
    private Node3D? _model;
    private float _fitK = 1f;
    private Vector3 _fitPos;

    /// <summary>
    /// Lưu toạ độ pose gốc vào CUSTOM0 của mesh cơ thể để shader vẽ quần áo ôm sát tuyệt đối,
    /// rồi gắn mắt, miệng, tóc và phụ kiện vừa khít vào xương đầu.
    /// </summary>
    private void BuildOutfit(Node3D model)
    {
        var index = new Dictionary<string, int>();
        for (var i = 0; i < _bones.Length; i++) index.TryAdd(_bones[i], i);
        int Bone(string name) => index.GetValueOrDefault(name, -1);

        var toModel = Transform3D.Identity;
        for (Node3D n = _skeleton; n != model; n = n.GetParent<Node3D>()) toModel = n.Transform * toModel;
        var toSkeleton = toModel.AffineInverse();

        // Quét tất cả surface: tìm head (surface có đỉnh cao nhất) và body (các surface còn lại).
        var head = new Aabb();
        var headVerts = new List<Vector3>();
        foreach (var meshInst in model.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>())
        {
            var srcMesh = meshInst.Mesh as ArrayMesh;
            if (srcMesh == null) continue;
            var skin = meshInst.Skin;
            var binds = new Transform3D[skin.GetBindCount()];
            for (var i = 0; i < binds.Length; i++)
            {
                var bone = skin.GetBindBone(i);
                if (bone < 0) bone = _skeleton.FindBone(skin.GetBindName(i));
                binds[i] = toModel * _skeleton.GetBoneGlobalRest(bone) * skin.GetBindPose(i);
            }

            // Tính vị trí rest-pose cho từng surface.
            var surfaceCount = srcMesh.GetSurfaceCount();
            var surfaceRest = new Vector3[surfaceCount][];
            var surfaceBoxes = new Aabb[surfaceCount];
            var headSurface = -1;
            var bestY = float.NegativeInfinity;

            for (var s = 0; s < surfaceCount; s++)
            {
                var arrays = srcMesh.SurfaceGetArrays(s);
                var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                var per = bones.Length / vertices.Length;
                var rest = new Vector3[vertices.Length];
                var box = new Aabb();
                for (var v = 0; v < vertices.Length; v++)
                {
                    var p = Vector3.Zero;
                    for (var j = v * per; j < (v + 1) * per; j++)
                        if (weights[j] > 0) p += binds[bones[j]] * vertices[v] * weights[j];
                    var sp = toSkeleton * p;
                    rest[v] = sp;
                    box = v == 0 ? new Aabb(sp, Vector3.Zero) : box.Expand(sp);
                }
                surfaceRest[s] = rest;
                surfaceBoxes[s] = box;
                if (box.End.Y > bestY)
                {
                    bestY = box.End.Y;
                    headSurface = s;
                }
            }

            // Tạo bản sao ArrayMesh có gắn CUSTOM0 = rest_pos cho phần cơ thể (non-head).
            var newMesh = new ArrayMesh();
            for (var s = 0; s < surfaceCount; s++)
            {
                var arrays = srcMesh.SurfaceGetArrays(s);
                var isHead = s == headSurface && bestY > head.End.Y;
                if (isHead)
                {
                    head = surfaceBoxes[s];
                    headVerts.Clear();
                    headVerts.AddRange(surfaceRest[s]);
                    newMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                    var origMat = srcMesh.SurfaceGetMaterial(s);
                    if (origMat != null)
                        newMesh.SurfaceSetMaterial(s, origMat);
                }
                else
                {
                    var rest = surfaceRest[s];
                    var custom0 = new float[rest.Length * 4];
                    for (var v = 0; v < rest.Length; v++)
                    {
                        var p = rest[v];
                        custom0[v * 4] = p.X;
                        custom0[v * 4 + 1] = p.Y;
                        custom0[v * 4 + 2] = p.Z;
                        custom0[v * 4 + 3] = 1f;
                    }
                    arrays[(int)Mesh.ArrayType.Custom0] = custom0;
                    var flags = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
                    newMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: flags);
                    newMesh.SurfaceSetMaterial(s, _bodyMat);
                }
            }
            meshInst.Mesh = newMesh;
            for (var s = 0; s < surfaceCount; s++)
            {
                if (s != headSurface)
                    meshInst.SetSurfaceOverrideMaterial(s, _bodyMat);
            }
        }

        // Gắn mắt, miệng, tóc và phụ kiện lên xương đầu.
        var headBone = Bone("Bone002");
        var hMin = head.Position;
        var hMax = head.End;
        var hCenter = (hMin + hMax) / 2f;
        var hSize = hMax - hMin;

        // Đo độ sâu mặt trước chính xác tại toạ độ (x, y) để mắt & miệng nằm sát mặt, không bị lồi.
        float SurfaceFrontZ(float x, float y, float radius)
        {
            var maxZ = hCenter.Z;
            var found = false;
            var r2 = radius * radius;
            foreach (var v in headVerts)
            {
                var dx = v.X - x;
                var dy = v.Y - y;
                if (dx * dx + dy * dy <= r2 && v.Z > maxZ)
                {
                    maxZ = v.Z;
                    found = true;
                }
            }
            return found ? maxZ : hMax.Z;
        }

        var eyeY = hMin.Y + hSize.Y * .54f;
        var eyeDx = hSize.X * .19f;
        var eyeR = hSize.Y * .068f;
        foreach (var sign in new[] { -1f, 1f })
        {
            var ex = hCenter.X + sign * eyeDx;
            var ez = SurfaceFrontZ(ex, eyeY, eyeR * 1.4f);
            var eye = AddPart(headBone, new Transform3D(Basis.Identity, new Vector3(ex, eyeY, ez - eyeR * .28f)),
                new SphereMesh { Radius = eyeR, Height = eyeR * 2f, Material = _faceMat });
            eye.Scale = new Vector3(.92f, 1.0f, .52f);
            _eyes.Add(eye);
        }
        var mouthY = hMin.Y + hSize.Y * .32f;
        var mouthZ = SurfaceFrontZ(hCenter.X, mouthY, hSize.X * .12f);
        AddPart(headBone, new Transform3D(Basis.Identity, new Vector3(hCenter.X, mouthY, mouthZ - .008f)),
            new SphereMesh { Radius = hSize.Y * .065f, Height = hSize.Y * .03f, Material = _faceMat });

        // Tóc ngắn / dài ôm đỉnh đầu.
        _hairShort = AddHeadGroup(headBone);
        AddChildAt(_hairShort, headBone, new Vector3(hCenter.X, hCenter.Y + hSize.Y * .13f, hCenter.Z - hSize.Z * .04f),
            new SphereMesh { Radius = hSize.X * .53f, Height = hSize.Y * .82f, Material = _hairMat });
        AddChildAt(_hairShort, headBone, new Vector3(hCenter.X, hMax.Y - hSize.Y * .19f, hCenter.Z + hSize.Z * .18f),
            new BoxMesh { Size = new Vector3(hSize.X * .82f, hSize.Y * .19f, hSize.Z * .42f), Material = _hairMat });

        _hairLong = AddHeadGroup(headBone);
        AddChildAt(_hairLong, headBone, new Vector3(hCenter.X, hCenter.Y + hSize.Y * .13f, hCenter.Z - hSize.Z * .04f),
            new SphereMesh { Radius = hSize.X * .54f, Height = hSize.Y * .84f, Material = _hairMat });
        AddChildAt(_hairLong, headBone, new Vector3(hCenter.X, hCenter.Y - hSize.Y * .18f, hCenter.Z - hSize.Z * .24f),
            new BoxMesh { Size = new Vector3(hSize.X * .98f, hSize.Y * .96f, hSize.Z * .48f), Material = _hairMat });

        // Phụ kiện: mũ lưỡi trai, tai mèo, kính.
        _accCap = AddHeadGroup(headBone);
        AddChildAt(_accCap, headBone, new Vector3(hCenter.X, hMax.Y - hSize.Y * .18f, hCenter.Z),
            new SphereMesh { Radius = hSize.X * .56f, Height = hSize.Y * .52f, Material = _accMat });
        AddChildAt(_accCap, headBone, new Vector3(hCenter.X, hMax.Y - hSize.Y * .28f, hCenter.Z + hSize.Z * .42f),
            new BoxMesh { Size = new Vector3(hSize.X * .78f, hSize.Y * .07f, hSize.Z * .52f), Material = _accMat });

        _accCatEars = AddHeadGroup(headBone);
        foreach (var sign in new[] { -1f, 1f })
        {
            var ear = AddChildAt(_accCatEars, headBone,
                new Vector3(hCenter.X + sign * hSize.X * .32f, hMax.Y + hSize.Y * .02f, hCenter.Z),
                new PrismMesh { Size = new Vector3(hSize.X * .24f, hSize.Y * .28f, hSize.Z * .16f), Material = _accMat });
            ear.RotateZ(-sign * .28f);
        }

        _accGlasses = AddHeadGroup(headBone);
        var glassZ = SurfaceFrontZ(hCenter.X, eyeY, hSize.X * .22f) + .035f;
        var glassMat = new StandardMaterial3D { AlbedoColor = new Color("1f1c1d"), Roughness = .25f, Metallic = .4f };
        foreach (var sign in new[] { -1f, 1f })
            AddChildAt(_accGlasses, headBone, new Vector3(hCenter.X + sign * eyeDx, eyeY, glassZ),
                new BoxMesh { Size = new Vector3(hSize.X * .28f, hSize.Y * .16f, .04f), Material = glassMat });
        AddChildAt(_accGlasses, headBone, new Vector3(hCenter.X, eyeY, glassZ),
            new BoxMesh { Size = new Vector3(hSize.X * .16f, hSize.Y * .04f, .04f), Material = glassMat });
    }

    private Node3D AddHeadGroup(int bone)
    {
        var group = new Node3D();
        if (bone < 0) return group;
        var attach = new BoneAttachment3D { BoneIdx = bone };
        _skeleton.AddChild(attach);
        attach.AddChild(group);
        return group;
    }

    private MeshInstance3D AddChildAt(Node3D group, int bone, Vector3 skeletonPos, Mesh mesh)
    {
        var node = new MeshInstance3D { Mesh = mesh };
        group.AddChild(node);
        node.Transform = _skeleton.GetBoneGlobalRest(bone).AffineInverse() * new Transform3D(Basis.Identity, skeletonPos);
        return node;
    }

    private MeshInstance3D AddPart(int bone, Transform3D target, Mesh mesh)
    {
        if (bone < 0) return new MeshInstance3D();
        var attach = new BoneAttachment3D { BoneIdx = bone };
        _skeleton.AddChild(attach);
        var node = new MeshInstance3D { Mesh = mesh };
        attach.AddChild(node);
        // Vị trí mong muốn được ghi ở pose gốc: chuyển về hệ toạ độ của xương.
        node.Transform = _skeleton.GetBoneGlobalRest(bone).AffineInverse() * target;
        return node;
    }

    /// <summary>Áp avatar: màu da, kiểu mắt, tóc, áo, quần, giày, phụ kiện và texture trang phục đã mua.</summary>
    public void ApplyAvatar(Dictionary<string, string>? avatar, Func<string, Task<byte[]>>? loadAsset = null)
    {
        avatar ??= new Dictionary<string, string>();
        SetSkin(avatar.GetValueOrDefault("skinColor", "#f2c9a0"));
        SetBodyScale(ParseScale(avatar.GetValueOrDefault("bodyHeight", "1")), ParseScale(avatar.GetValueOrDefault("bodyWidth", "1")));

        var isEyesB = avatar.GetValueOrDefault("eyes", "eyes-a") == "eyes-b";
        var eyeScale = isEyesB ? new Vector3(.92f, .52f, .52f) : new Vector3(.92f, 1.0f, .52f);
        foreach (var eye in _eyes) eye.Scale = eyeScale;

        var hair = avatar.GetValueOrDefault("hair", "hair-short");
        if (_hairShort != null) _hairShort.Visible = hair == "hair-short";
        if (_hairLong != null) _hairLong.Visible = hair == "hair-long";

        var acc = avatar.GetValueOrDefault("accessory", "");
        if (_accCap != null) _accCap.Visible = acc == "accessories-cap";
        if (_accCatEars != null) _accCatEars.Visible = acc == "accessories-cat_ears";
        if (_accGlasses != null) _accGlasses.Visible = acc == "accessories-glasses";

        var isDress = avatar.GetValueOrDefault("top", "top-sweater") == "top-dress";
        var isShorts = avatar.GetValueOrDefault("bottom", "bottom-pants") == "bottom-shorts";
        var isBoot = avatar.GetValueOrDefault("shoes", "shoes-shoes") == "shoes-rain_boots";

        _bodyMat.SetShaderParameter("has_shirt_tex", false);
        _bodyMat.SetShaderParameter("has_pants_tex", false);
        _bodyMat.SetShaderParameter("shirt_color", isDress ? DefaultDress : DefaultShirt);
        _bodyMat.SetShaderParameter("pants_color", isShorts ? DefaultShorts : DefaultPants);
        _bodyMat.SetShaderParameter("shoe_color", isBoot ? DefaultBoot : DefaultShoe);
        _bodyMat.SetShaderParameter("is_dress", isDress);
        _bodyMat.SetShaderParameter("is_boot", isBoot);
        _bodyMat.SetShaderParameter("shirt_bottom_y", isDress ? -0.62f : 0.30f);
        _bodyMat.SetShaderParameter("sleeve_end_x", isDress ? 1.18f : 1.92f);
        _bodyMat.SetShaderParameter("pants_end_y", isShorts ? -0.78f : -2.02f);
        _bodyMat.SetShaderParameter("shoe_top_y", isBoot ? -1.45f : -2.18f);

        _ = WearAsync("shirt", avatar.GetValueOrDefault("shirt", ""), loadAsset);
        _ = WearAsync("pants", avatar.GetValueOrDefault("pants", ""), loadAsset);
    }

    private static readonly Dictionary<string, Texture2D> OutfitCache = new();

    private async Task WearAsync(string slot, string id, Func<string, Task<byte[]>>? loadAsset)
    {
        if (id == "" || loadAsset == null) return;
        var seq = ++_outfitSeq;
        Texture2D? texture = null;
        // Cache toàn cục: nhiều nhân vật cùng mặc một món không phải tải lại PNG.
        if (OutfitCache.TryGetValue(id, out var cached)) texture = cached;
        else
        {
            try
            {
                var png = await loadAsset(id);
                var img = new Image();
                if (img.LoadPngFromBuffer(png) != Error.Ok) return;
                texture = ImageTexture.CreateFromImage(img);
                if (OutfitCache.Count >= 64) OutfitCache.Clear();
                OutfitCache[id] = texture;
            }
            catch { return; }
        }
        // Chỉ kết quả mới nhất được áp, tránh texture cũ đè texture mới.
        if (texture == null || seq != _outfitSeq || !IsInsideTree()) return;
        if (slot == "shirt")
        {
            _bodyMat.SetShaderParameter("shirt_tex", texture);
            _bodyMat.SetShaderParameter("has_shirt_tex", true);
        }
        else if (slot == "pants")
        {
            _bodyMat.SetShaderParameter("pants_tex", texture);
            _bodyMat.SetShaderParameter("has_pants_tex", true);
        }
    }

    // ---------- áp pose lên xương ----------
    private static Quaternion Rx(float a) => new(Vector3.Right, a);
    private static Quaternion Ry(float a) => new(Vector3.Up, a);
    private static Quaternion Rz(float a) => new(Vector3.Back, a);

    private void Apply(float[] a)
    {
        float P(C c) => a[(int)c];
        _rig.Rotation = new Vector3(P(C.rx), P(C.ry), P(C.rz)); // thứ tự YXZ (mặc định của Godot)
        _rig.Position = new Vector3(0, P(C.dy), 0);

        var acc = new Quaternion[_rest.Length];
        var done = new bool[_rest.Length];
        Quaternion Walk(int i)
        {
            if (done[i]) return acc[i];
            var parentIndex = _skeleton.GetBoneParent(i);
            var parent = parentIndex < 0
                ? _skeleton.Basis.GetRotationQuaternion()
                : Walk(parentIndex);
            var rest = _rest[i];
            // Xoay theo trục MÔ HÌNH (không phụ thuộc hướng xương) nên công thức đối xứng trái/phải.
            Quaternion? world = _bones[i] switch
            {
                "Bone001" => Rx(P(C.tx)) * Ry(P(C.ty)) * Rz(P(C.tz)),
                "Bone002" => Rx(P(C.hx)) * Ry(P(C.hy)) * Rz(P(C.hz)),
                "Bone004" => Rx(-P(C.aRs)) * Rz(P(C.aRa)),
                "Bone008" => Rx(-P(C.aLs)) * Rz(-P(C.aLa)),
                "Bone012" => Rx(-P(C.hRs)) * Rz(-P(C.hRa)),
                "Bone016" => Rx(-P(C.hLs)) * Rz(P(C.hLa)),
                "Bone013" => Rx(P(C.hRk)),
                "Bone017" => Rx(P(C.hLk)),
                _ => null,
            };
            var q = world is { } r ? (parent.Inverse() * r * parent * rest).Normalized()
                : _bones[i] == "Bone005" ? Rx(P(C.aRe)) * rest
                : _bones[i] == "Bone009" ? Rx(P(C.aLe)) * rest
                : rest;
            _skeleton.SetBonePoseRotation(i, q);
            done[i] = true;
            return acc[i] = (parent * q).Normalized();
        }
        for (var i = 0; i < _rest.Length; i++) Walk(i);
    }

    // ---------- máy trạng thái / trộn ----------
    private readonly Pose _out = new(), _snap = new(), _cur = new(), _a = new(), _b = new(), _tmp = new();
    private float _t, _ph, _sp, _fade = 1, _fadeTime = .18f, _fallT, _landT = 99;
    private bool _wasGround = true;
    private string _mode = "idle";
    private string? _emote;
    private float _emoteT, _emoteW;
    private bool _ending;

    public string Mode => _mode;
    public string Emote => _emote != null && !_ending ? _emote : "";

    public void Play(string name)
    {
        if (!Emotes.ContainsKey(name)) return;
        if (_emote == null || _ending) _emoteW = 0;
        _emote = name;
        _emoteT = 0;
        _ending = false;
    }

    public void StopEmote() => _ending = _emote != null;

    private void Sample(string name, float t, Pose into, float d = 1)
    {
        into.Neutral();
        Clip(name, into, t, _ph, d);
    }

    public void Animate(float dt, State st)
    {
        _t += dt;
        _sp += (st.Speed - _sp) * MathF.Min(1, dt * 10);
        var mode = st.Swimming ? "swim"
            : st.Climbing ? "climb"
            : st.Sitting ? "sit"
            : !st.OnGround ? (st.Vy > 1 ? "jump" : "fall")
            : st.Crouching ? (st.Speed > .5f ? "crouchWalk" : "crouch")
            : st.Speed > .5f ? (st.Speed > 15 ? "run" : "walk") : "idle";
        var rate = mode == "crouchWalk" ? 6 : mode == "climb" ? 6 : mode == "sit" ? 0 : _sp * .56f;
        _ph = (_ph + dt * rate) % (Tau * 50);

        if (!st.OnGround) _fallT += dt;
        else
        {
            if (!_wasGround && _fallT > .35f) _landT = 0;
            _fallT = 0;
        }
        _wasGround = st.OnGround;
        _landT += dt;

        if (mode != _mode)
        {
            Array.Copy(_out.V, _snap.V, N);
            _mode = mode;
            _fade = 0;
            _fadeTime = mode == "jump" ? .08f : mode == "idle" ? .22f : .15f;
        }
        _fade = MathF.Min(1, _fade + dt / _fadeTime);

        if (mode is "walk" or "run")
        {
            Sample("walk", _t, _a);
            Sample("run", _t, _b);
            var w = Sm((_sp - 14) / 8);
            for (var i = 0; i < N; i++) _cur.V[i] = _a.V[i] + (_b.V[i] - _a.V[i]) * w;
            var f = MathF.Min(1, _sp / 5);
            _tmp.Neutral();
            foreach (var c in Stride) _cur.V[(int)c] = _tmp[c] + (_cur.V[(int)c] - _tmp[c]) * f;
        }
        else Sample(mode, _t, _cur);

        if (_landT < .3f && mode is "idle" or "walk" or "run")
        {
            Sample("land", _landT, _tmp, .3f);
            _a.Neutral();
            var weight = mode == "idle" ? 1 : .6f;
            foreach (var c in new[] { C.dy, C.tx, C.hx, C.hRs, C.hLs, C.hRk, C.hLk, C.hRa, C.hLa })
                _cur.V[(int)c] += (_tmp[c] - _a[c]) * weight;
        }

        var blend = Sm(_fade);
        for (var i = 0; i < N; i++) _out.V[i] = _snap.V[i] + (_cur.V[i] - _snap.V[i]) * blend;
        _out.V[(int)C.ry] = Wrap(_out.V[(int)C.ry]);

        ApplyEmote(dt, st);
        Apply(_out.V);
    }

    private void ApplyEmote(float dt, State st)
    {
        if (_emote == null) return;
        _emoteT += dt;
        var duration = Emotes[_emote];
        var action = _emote is "hurt" or "attack" or "punch" or "swing" or "dead";
        if ((!action && (st.Moving || !st.OnGround) && _emoteT > .25f) || _emoteT >= duration) _ending = true;
        _emoteW += ((_ending ? 0 : 1) - _emoteW) * MathF.Min(1, dt / (_ending ? .18f : .14f) * 3);
        if (_ending && _emoteW < .01f)
        {
            _emote = null;
            _ending = false;
            _emoteW = 0;
            return;
        }

        var time = _emote == "dead" ? MathF.Min(_emoteT, 2) : _emoteT;
        _tmp.Neutral();
        Clip(_emote, _tmp, time, _ph, float.IsInfinity(duration) ? 1 : duration);
        var w = MathF.Min(1, _emoteW * 1.15f);
        var upper = _emote is "attack" or "punch" or "swing";
        for (var i = 0; i < N; i++)
        {
            if (!_tmp.Set[i] || (upper && Lower.Contains(((C)i).ToString()))) continue;
            var delta = _tmp.V[i] - _out.V[i];
            _out.V[i] += (i == (int)C.ry ? Wrap(delta) : delta) * w;
        }
    }
}
