using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Noobietoria.UI.Material;

namespace Noobietoria.Game;

/// <summary>Khung 3D nhỏ trong giao diện: nhân vật đứng idle, kéo chuột để xoay.</summary>
public partial class CharacterPreview : SubViewportContainer
{
    private readonly Pauly _pauly = new();

    public CharacterPreview()
    {
        Stretch = true;
        var viewport = new SubViewport { OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X };
        AddChild(viewport);
        Stage.AddLight(viewport, Colors.Transparent);
        viewport.AddChild(_pauly);
        var camera = new Camera3D { Position = new Vector3(0, .15f, 3.9f), Fov = 38 };
        viewport.AddChild(camera);
        _pauly.Position = new Vector3(0, 0, 0);
    }

    public void SetSkin(string hex) => _pauly.SetSkin(hex);

    public void ApplyAvatar(Dictionary<string, string>? avatar, Func<string, Task<byte[]>>? loadAsset = null) =>
        _pauly.ApplyAvatar(avatar, loadAsset);

    public override void _Process(double delta) => _pauly.Animate((float)delta, new Pauly.State(OnGround: true));

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && (m.ButtonMask & MouseButtonMask.Left) != 0)
            _pauly.RotateY(m.Relative.X * .01f);
    }
}

/// <summary>Ảnh xem trước của một thế giới, chỉ vẽ một lần.</summary>
public static class WorldPreview
{
    public static Control Create(string gameId, Vector2I size)
    {
        var world = Worlds.Get(gameId);
        var container = new SubViewportContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var viewport = new SubViewport
        {
            Size = size, OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
        };
        container.AddChild(viewport);
        Stage.AddLight(viewport, world.Sky);
        viewport.AddChild(Stage.Build(world));
        var camera = new Camera3D { Fov = 45 };
        viewport.AddChild(camera);
        camera.LookAtFromPosition(world.PreviewFrom, world.PreviewAt);
        return container;
    }
}

public static class Stage
{
    /// <summary>Bảng màu BrickColor kinh điển của Roblox (rút gọn các màu hay dùng).</summary>
    public static Color? BrickColorOf(string name)
    {
        var v = (name ?? "").Trim().ToLowerInvariant();
        return v switch
        {
            "bright red" or "crimson" => new Color("#c4281c"),
            "really red" => new Color("#ff0000"),
            "bright orange" => new Color("#da8541"),
            "neon orange" => new Color("#ff5f1f"),
            "bright yellow" => new Color("#f5cd30"),
            "new yeller" => new Color("#ffe900"),
            "cool yellow" => new Color("#ffe28a"),
            "bright green" => new Color("#4b974b"),
            "dark green" or "forest green" => new Color("#287f47"),
            "lime green" or "br. yellowish green" => new Color("#a4bd47"),
            "bright blue" => new Color("#0d69ac"),
            "really blue" => new Color("#0000ff"),
            "pastel blue" or "light blue" => new Color("#80bbdb"),
            "bright violet" or "purple" => new Color("#6b327c"),
            "magenta" => new Color("#aa00aa"),
            "hot pink" => new Color("#ff0da6"),
            "pink" => new Color("#ffafff"),
            "medium stone grey" or "grey" or "gray" => new Color("#a3a2a5"),
            "dark stone grey" => new Color("#635f62"),
            "light stone grey" => new Color("#e5e4df"),
            "institutional white" or "white" => new Color("#f2f3f3"),
            "black" => new Color("#1b2a35"),
            "brown" => new Color("#7c5b45"),
            "reddish brown" => new Color("#98573d"),
            "dark orange" => new Color("#99300b"),
            "toothpaste" => new Color("#00fff0"),
            "pastel teal" => new Color("#0fbfbf"),
            _ => v.StartsWith('#') && v.Length >= 7 ? new Color(v) : null,
        };
    }

    /// <summary>
    /// Áp dụng chất liệu Roblox (Material) và độ phản chiếu (Reflectance) lên material Godot:
    /// Neon phát sáng, Metal/Foil kim loại, Glass/Ice bóng, Brick/Concrete nhám...
    /// </summary>
    public static void ApplySurface(StandardMaterial3D mat, string material, float reflectance)
    {
        switch ((material ?? "").Trim())
        {
            case "Neon":
                mat.EmissionEnabled = true;
                mat.Emission = mat.AlbedoColor;
                mat.EmissionEnergyMultiplier = 1.6f;
                mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                break;
            case "Metal" or "CorrodedMetal" or "DiamondPlate" or "Foil":
                mat.Metallic = .9f;
                mat.Roughness = material == "Foil" ? .35f : .55f;
                break;
            case "Glass" or "Ice":
                mat.Roughness = .08f;
                mat.Metallic = .15f;
                break;
            case "Marble":
                mat.Metallic = .3f;
                mat.Roughness = .3f;
                break;
            case "Wood" or "Brick" or "Concrete" or "Slate" or "Granite" or "Pebble" or "Sand":
                mat.Roughness = .97f;
                break;
            case "ForceField":
                mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                mat.RimEnabled = true;
                break;
            default: // Plastic / SmoothPlastic
                mat.Roughness = material == "SmoothPlastic" ? .45f : .85f;
                break;
        }
        if (reflectance > 0f) mat.Metallic = Math.Max(mat.Metallic, Math.Clamp(reflectance, 0f, 1f));
    }

    public static void AddLight(Node parent, Color sky)
    {
        var environment = new Godot.Environment
        {
            BackgroundMode = sky.A > 0 ? Godot.Environment.BGMode.Color : Godot.Environment.BGMode.ClearColor,
            BackgroundColor = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = .35f,
        };
        parent.AddChild(new WorldEnvironment { Environment = environment });
        var sun = new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0), LightEnergy = .65f, ShadowEnabled = sky.A > 0 };
        parent.AddChild(sun);
    }

    public static Mesh BuildMesh(Block b, StandardMaterial3D? material = null)
    {
        var mat = material ?? new StandardMaterial3D
        {
            AlbedoColor = b.Color,
            Roughness = .85f,
            Transparency = b.Transparency > .01f ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
        };
        if (b.Transparency > .01f)
            mat.AlbedoColor = new Color(b.Color, Math.Clamp(1f - b.Transparency, 0f, 1f));
        ApplySurface(mat, b.Material, b.Reflectance);
        return b.Shape switch
        {
            "Sphere" => new SphereMesh
            {
                Radius = MathF.Max(.05f, b.Size.X * .5f),
                Height = MathF.Max(.1f, b.Size.Y),
                Material = mat,
            },
            "Cylinder" => new CylinderMesh
            {
                TopRadius = MathF.Max(.05f, MathF.Min(b.Size.X, b.Size.Z) * .5f),
                BottomRadius = MathF.Max(.05f, MathF.Min(b.Size.X, b.Size.Z) * .5f),
                Height = MathF.Max(.1f, b.Size.Y),
                Material = mat,
            },
            "Wedge" => new PrismMesh
            {
                LeftToRight = 0f,
                Size = b.Size,
                Material = mat,
            },
            "Triangle" => new PrismMesh
            {
                LeftToRight = .5f,
                Size = b.Size,
                Material = mat,
            },
            _ => new BoxMesh { Size = b.Size, Material = mat },
        };
    }

    public static MeshInstance3D BuildNode(Block b)
    {
        var transparency = b.Type == "water" && b.Transparency <= .01f ? .45f : b.Transparency;
        var node = new MeshInstance3D
        {
            Position = b.Position,
            RotationDegrees = b.Orientation,
            Mesh = BuildMesh(b with { Transparency = transparency }),
            Transparency = transparency,
        };
        if (b.Type == "attachment")
        {
            node.Mesh = new SphereMesh
            {
                Radius = .28f,
                Height = .56f,
                Material = new StandardMaterial3D { AlbedoColor = new Color("#ffd166"), EmissionEnabled = true, Emission = new Color("#ffd166"), EmissionEnergyMultiplier = .6f },
            };
        }
        return node;
    }

    /// <summary>Gắn texture PNG (từ asset) lên một MeshInstance — script/Studio đặt Texture trên part.</summary>
    public static void ApplyTexture(MeshInstance3D node, byte[] png)
    {
        try
        {
            var img = new Image();
            img.LoadPngFromBuffer(png);
            if (img.IsEmpty()) return;
            var tex = ImageTexture.CreateFromImage(img);
            foreach (var surface in new[] { 0 })
                if (node.Mesh?.SurfaceGetMaterial(surface) is StandardMaterial3D mat)
                {
                    mat.AlbedoTexture = tex;
                    mat.Uv1Scale = Vector3.One;
                }
        }
        catch { /* PNG lỗi thì bỏ qua */ }
    }

    public static Node3D Build(World world) => Build(world, null);

    /// <summary>Dựng thế giới; nếu có loader thì nạp texture assetId cho part (async).</summary>
    public static Node3D Build(World world, Func<string, Task<byte[]>>? loadAsset)
    {
        var root = new Node3D();
        var textured = new List<(MeshInstance3D Node, string Asset)>();
        foreach (var block in world.Blocks)
        {
            var node = BuildNode(block);
            root.AddChild(node);
            if (loadAsset != null && block.Texture != "")
                textured.Add((node, block.Texture));
        }
        if (textured.Count > 0 && loadAsset != null)
        {
            var loader = loadAsset;
            _ = Task.Run(async () =>
            {
                foreach (var (node, asset) in textured)
                {
                    try
                    {
                        var png = await loader(asset);
                        CallDeferredOn(root, node, png);
                    }
                    catch { /* bỏ qua asset lỗi */ }
                }
            });
        }
        return root;
    }

    private static void CallDeferredOn(Node root, MeshInstance3D node, byte[] png)
    {
        root.CallDeferred(nameof(ApplyTextureDeferred), node, png);
    }

    private static void ApplyTextureDeferred(Node node, byte[] png)
    {
        if (node is MeshInstance3D mesh && GodotObject.IsInstanceValid(mesh)) ApplyTexture(mesh, png);
    }
}
