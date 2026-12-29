using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Noobietoria.Game;

namespace Noobietoria.Studio;

/// <summary>Viewport 3D trực quan cho Noobietoria Studio: xoay/zoom camera, click chọn khối, kéo Move/Scale/Rotate.</summary>
public partial class StudioViewport : SubViewportContainer
{
    public event Action<StudioPart?>? PartSelected;
    public event Action<StudioPart>? PartTransformed;
    /// <summary>Kích khi bắt đầu kéo di chuyển/cỡ/xoay một khối (để Studio đẩy undo).</summary>
    public event Action? DragStarted;

    private readonly SubViewport _viewport = new();
    private readonly WorldEnvironment _worldEnv = new();
    private readonly DirectionalLight3D _sun = new();
    private readonly Node3D _partsRoot = new();
    private readonly Node3D _gizmoRoot = new();
    private readonly MeshInstance3D _selectionBox = new();
    private readonly Camera3D _camera = new() { Fov = 55 };
    private readonly Dictionary<string, MeshInstance3D> _meshes = new();

    private StudioProject? _project;
    private StudioPart? _selected;
    private StudioTool _tool = StudioTool.Select;
    private Vector3 _focus = new(0, 2, 0);
    private float _yaw = .65f, _pitch = .5f, _distance = 32f;
    private bool _draggingPart;

    // ---- Snapping (ô Move / Rotate trên toolbar) ----
    public bool SnapMove = true, SnapRotate = true;
    public float MoveStep = 1f, RotateStep = 45f;

    private static float SnapTo(float value, float step) => step > 0f ? MathF.Round(value / step) * step : value;

    // ---- Multi-select: giữ Ctrl và click để chọn thêm nhiều khối ----
    private readonly HashSet<string> _multi = new();
    private readonly Dictionary<string, MeshInstance3D> _multiBoxes = new();
    private readonly Dictionary<string, Vector3> _dragOrigins = new();
    private Vector3 _dragFromPos;

    public StudioViewport()
    {
        Stretch = true;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        CustomMinimumSize = new Vector2(360, 300);
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.Click;

        _viewport.OwnWorld3D = true;
        _viewport.Msaa3D = Viewport.Msaa.Msaa4X;
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        AddChild(_viewport);

        _worldEnv.Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color("#8cc4ee"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = .4f,
        };
        _viewport.AddChild(_worldEnv);

        _sun.RotationDegrees = new Vector3(-50, 35, 0);
        _sun.LightEnergy = .7f;
        _sun.ShadowEnabled = true;
        _viewport.AddChild(_sun);

        _viewport.AddChild(BuildGrid());
        _viewport.AddChild(_partsRoot);
        _viewport.AddChild(_gizmoRoot);
        _viewport.AddChild(_camera);

        _selectionBox.Mesh = new BoxMesh
        {
            Size = Vector3.One,
            Material = new StandardMaterial3D
            {
                AlbedoColor = new Color(1f, .6f, .62f, .22f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        _selectionBox.Visible = false;
        _gizmoRoot.AddChild(_selectionBox);

        UpdateCamera();
    }

    public void SetTool(StudioTool tool)
    {
        _tool = tool;
        UpdateSelectionBox();
    }

    public void SetProject(StudioProject project)
    {
        _project = project;
        Rebuild();
    }

    public void SelectPart(StudioPart? part)
    {
        _selected = part;
        _multi.Clear();
        UpdateSelectionBox();
    }

    /// <summary>Tất cả khối đang được chọn (khối chính + các khối giữ Ctrl).</summary>
    public List<StudioPart> SelectedParts()
    {
        if (_project == null) return new List<StudioPart>();
        var list = new List<StudioPart>();
        if (_selected != null) list.Add(_selected);
        foreach (var g in _multi)
        {
            var p = _project.Parts.FirstOrDefault(x => x.Guid == g);
            if (p != null && p != _selected) list.Add(p);
        }
        return list;
    }

    public void ClearMultiSelection()
    {
        _multi.Clear();
        UpdateSelectionBox();
    }

    public void FocusSelected()
    {
        if (_selected == null) return;
        _focus = _selected.Pos;
        _distance = MathF.Max(8f, _selected.Size.Length() * 1.8f);
        UpdateCamera();
    }

    public void Rebuild()
    {
        if (_project == null) return;
        try
        {
            if (_worldEnv.Environment != null && _project.Sky.StartsWith('#'))
                _worldEnv.Environment.BackgroundColor = new Color(_project.Sky);
        }
        catch { /* giữ màu trời cũ */ }

        foreach (var child in _partsRoot.GetChildren())
        {
            _partsRoot.RemoveChild(child);
            child.QueueFree();
        }
        _meshes.Clear();
        foreach (var g in _multi.ToList())
            if (_project.Parts.All(x => x.Guid != g)) _multi.Remove(g);

        foreach (var p in _project.Parts)
        {
            var node = Stage.BuildNode(p.ToBlock());
            _partsRoot.AddChild(node);
            _meshes[p.Guid] = node;
        }
        UpdateSelectionBox();
    }

    public void RefreshPart(StudioPart p)
    {
        if (!_meshes.TryGetValue(p.Guid, out var old))
        {
            Rebuild();
            return;
        }
        var replacement = Stage.BuildNode(p.ToBlock());
        _partsRoot.RemoveChild(old);
        old.QueueFree();
        _partsRoot.AddChild(replacement);
        _meshes[p.Guid] = replacement;
        UpdateSelectionBox();
    }

    private void UpdateSelectionBox()
    {
        if (_selected == null || !_meshes.ContainsKey(_selected.Guid))
        {
            _selectionBox.Visible = false;
        }
        else
        {
            _selectionBox.Visible = true;
            _selectionBox.Position = _selected.Pos;
            _selectionBox.RotationDegrees = _selected.Orientation;
            _selectionBox.Scale = _selected.Size.Max(Vector3.One * .3f) + Vector3.One * .16f;
        }
        if (_project == null) return;

        // Box chọn phụ cho từng khối multi-select.
        var live = new HashSet<string>(_multi);
        foreach (var g in _multiBoxes.Keys.ToList())
            if (!live.Contains(g))
            {
                _multiBoxes[g].QueueFree();
                _multiBoxes.Remove(g);
            }
        foreach (var g in _multi)
        {
            var p = _project.Parts.FirstOrDefault(x => x.Guid == g);
            if (p == null || p == _selected || !_meshes.ContainsKey(g)) continue;
            if (!_multiBoxes.TryGetValue(g, out var box))
            {
                box = new MeshInstance3D
                {
                    Mesh = new BoxMesh
                    {
                        Size = Vector3.One,
                        Material = new StandardMaterial3D
                        {
                            AlbedoColor = new Color(.6f, .8f, 1f, .18f),
                            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                        },
                    },
                };
                _gizmoRoot.AddChild(box);
                _multiBoxes[g] = box;
            }
            box.Position = p.Pos;
            box.RotationDegrees = p.Orientation;
            box.Scale = p.Size.Max(Vector3.One * .3f) + Vector3.One * .16f;
        }
    }

    private void UpdateCamera()
    {
        var offset = new Vector3(
            MathF.Sin(_yaw) * MathF.Cos(_pitch),
            MathF.Sin(_pitch),
            MathF.Cos(_yaw) * MathF.Cos(_pitch));
        _camera.LookAtFromPosition(_focus + offset * _distance, _focus);
    }

    private static Node3D BuildGrid()
    {
        var mesh = new ImmediateMesh();
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1, 1, 1, .18f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, mat);
        const int half = 60, step = 4;
        for (var i = -half; i <= half; i += step)
        {
            mesh.SurfaceAddVertex(new Vector3(i, 0.02f, -half));
            mesh.SurfaceAddVertex(new Vector3(i, 0.02f, half));
            mesh.SurfaceAddVertex(new Vector3(-half, 0.02f, i));
            mesh.SurfaceAddVertex(new Vector3(half, 0.02f, i));
        }
        mesh.SurfaceEnd();
        return new MeshInstance3D { Mesh = mesh };
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton b)
        {
            if (b.Pressed && b.ButtonIndex == MouseButton.WheelUp)
            {
                _distance = MathF.Max(4f, _distance * .88f);
                UpdateCamera();
                AcceptEvent();
            }
            else if (b.Pressed && b.ButtonIndex == MouseButton.WheelDown)
            {
                _distance = MathF.Min(180f, _distance * 1.12f);
                UpdateCamera();
                AcceptEvent();
            }
            else if (b.ButtonIndex == MouseButton.Left)
            {
                if (b.Pressed)
                {
                    GrabFocus();
                    var picked = PickPart(b.Position);
                    if (Godot.Input.IsKeyPressed(Key.Ctrl) && picked != null)
                    {
                        // Ctrl+click: thêm/bớt khối khỏi danh sách chọn nhiều.
                        if (_multi.Contains(picked.Guid)) _multi.Remove(picked.Guid);
                        else _multi.Add(picked.Guid);
                        _selected = picked;
                        UpdateSelectionBox();
                        PartSelected?.Invoke(_selected);
                        AcceptEvent();
                        return;
                    }
                    if (_tool == StudioTool.Select || picked != null && picked != _selected)
                    {
                        if (_selected == null || picked == null || picked != _selected) _multi.Clear();
                        _selected = picked;
                        UpdateSelectionBox();
                        PartSelected?.Invoke(_selected);
                    }
                    _draggingPart = _selected != null && _tool != StudioTool.Select && picked == _selected;
                    if (_draggingPart)
                    {
                        // Nhớ vị trí gốc của mọi khối được chọn để kéo di chuyển cả nhóm.
                        _dragOrigins.Clear();
                        _dragFromPos = _selected!.Pos;
                        foreach (var sp in SelectedParts()) _dragOrigins[sp.Guid] = sp.Pos;
                        DragStarted?.Invoke();
                    }
                    AcceptEvent();
                }
                else
                {
                    _draggingPart = false;
                }
            }
        }
        else if (e is InputEventMouseMotion m)
        {
            if ((m.ButtonMask & (MouseButtonMask.Right | MouseButtonMask.Middle)) != 0)
            {
                if ((m.ButtonMask & MouseButtonMask.Middle) != 0 || Godot.Input.IsKeyPressed(Key.Shift))
                {
                    var right = _camera.GlobalTransform.Basis.X;
                    var up = _camera.GlobalTransform.Basis.Y;
                    _focus -= right * (m.Relative.X * _distance * .0016f);
                    _focus += up * (m.Relative.Y * _distance * .0016f);
                }
                else
                {
                    _yaw -= m.Relative.X * .007f;
                    _pitch = Math.Clamp(_pitch + m.Relative.Y * .007f, -.3f, 1.45f);
                }
                UpdateCamera();
                AcceptEvent();
            }
            else if (_draggingPart && _selected != null && (m.ButtonMask & MouseButtonMask.Left) != 0)
            {
                var right = new Vector3(_camera.GlobalTransform.Basis.X.X, 0, _camera.GlobalTransform.Basis.X.Z).Normalized();
                var forward = new Vector3(-_camera.GlobalTransform.Basis.Z.X, 0, -_camera.GlobalTransform.Basis.Z.Z).Normalized();
                var scale = _distance * .0022f;
                switch (_tool)
                {
                    case StudioTool.Move:
                        if (Godot.Input.IsKeyPressed(Key.Shift))
                            _selected.Pos += new Vector3(0, -m.Relative.Y * scale, 0);
                        else
                            _selected.Pos += right * (m.Relative.X * scale) - forward * (m.Relative.Y * scale);
                        if (SnapMove)
                            _selected.Pos = new Vector3(
                                SnapTo(_selected.Pos.X, MoveStep),
                                SnapTo(_selected.Pos.Y, MoveStep),
                                SnapTo(_selected.Pos.Z, MoveStep));
                        // Kéo di chuyển cả nhóm multi-select theo cùng delta.
                        var groupDelta = _selected.Pos - _dragFromPos;
                        foreach (var (guid, origin) in _dragOrigins)
                        {
                            if (_selected.Guid == guid || !_multi.Contains(guid)) continue;
                            var other = _project?.Parts.FirstOrDefault(x => x.Guid == guid);
                            if (other != null) other.Pos = origin + groupDelta;
                            if (other != null) RefreshPart(other);
                        }
                        break;
                    case StudioTool.Scale:
                        // Giữ Shift: kéo dọc đổi chiều sâu Z thay vì chiều cao Y.
                        _selected.Size = Godot.Input.IsKeyPressed(Key.Shift)
                            ? new Vector3(MathF.Max(.2f, _selected.Size.X + m.Relative.X * scale), MathF.Max(.2f, _selected.Size.Y), MathF.Max(.2f, _selected.Size.Z + m.Relative.Y * scale))
                            : new Vector3(
                                MathF.Max(.2f, _selected.Size.X + m.Relative.X * scale),
                                MathF.Max(.2f, _selected.Size.Y - m.Relative.Y * scale),
                                MathF.Max(.2f, _selected.Size.Z));
                        break;
                    case StudioTool.Rotate:
                        _selected.Orientation += new Vector3(m.Relative.Y * .4f, m.Relative.X * .4f, 0);
                        if (SnapRotate)
                            _selected.Orientation = new Vector3(
                                SnapTo(_selected.Orientation.X, RotateStep),
                                SnapTo(_selected.Orientation.Y, RotateStep),
                                SnapTo(_selected.Orientation.Z, RotateStep));
                        break;
                }
                RefreshPart(_selected);
                PartTransformed?.Invoke(_selected);
                AcceptEvent();
            }
        }
        else if (e is InputEventKey { Pressed: true, Echo: false } k && k.Keycode == Key.F)
        {
            FocusSelected();
            AcceptEvent();
        }
    }

    private StudioPart? PickPart(Vector2 screenPos)
    {
        if (_project == null) return null;
        var origin = _camera.ProjectRayOrigin(screenPos);
        var dir = _camera.ProjectRayNormal(screenPos);
        StudioPart? best = null;
        var bestT = float.MaxValue;

        foreach (var p in _project.Parts)
        {
            // Bỏ qua khối trong suốt hoàn toàn (không nhìn thấy, không nên bắt).
            if (p.Transparency >= .99f) continue;
            // Đưa tia về hệ toạ độ xoay của khối để bắt đúng khối đã xoay.
            var inv = Basis.FromEuler(p.Orientation * MathF.PI / 180f).Inverse();
            var lo = inv * (origin - p.Pos);
            var ld = inv * dir;
            var half = p.Size.Max(Vector3.One * .35f) * .5f;
            if (RayIntersectsAabb(lo, ld, -half, half, out var t) && t < bestT)
            {
                bestT = t;
                best = p;
            }
        }
        return best;
    }

    private static bool RayIntersectsAabb(Vector3 origin, Vector3 dir, Vector3 min, Vector3 max, out float dist)
    {
        dist = 0f;
        var tMin = float.NegativeInfinity;
        var tMax = float.PositiveInfinity;
        for (var i = 0; i < 3; i++)
        {
            if (MathF.Abs(dir[i]) < 1e-6f)
            {
                if (origin[i] < min[i] || origin[i] > max[i]) return false;
            }
            else
            {
                var inv = 1f / dir[i];
                var t1 = (min[i] - origin[i]) * inv;
                var t2 = (max[i] - origin[i]) * inv;
                if (t1 > t2) (t1, t2) = (t2, t1);
                tMin = MathF.Max(tMin, t1);
                tMax = MathF.Min(tMax, t2);
                if (tMin > tMax) return false;
            }
        }
        if (tMax < 0f) return false;
        dist = tMin >= 0f ? tMin : tMax;
        return true;
    }
}
