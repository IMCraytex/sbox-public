using Sandbox.Volumes;

namespace Editor.MeshEditor;

/// <summary>
/// Types of volume/probe component the Volume tool can spawn from the selection bounds.
/// </summary>
public enum VolumeKind
{
	[Title( "Indirect Light Volume" ), Icon( "grid_view" )]
	IndirectLight,

	[Title( "Envmap Probe" ), Icon( "radio_button_unchecked" )]
	EnvmapProbe,

	[Title( "Post Process Volume" ), Icon( "gradient" )]
	PostProcess,

	[Title( "Volumetric Fog Volume" ), Icon( "dehaze" )]
	VolumetricFog,
}

/// <summary>
/// Creates lighting/render volumes sized to the selected faces (click faces to select them right here).
/// Tweak padding and press Create. Envmap probes can be auto-filled as a grid of sub-probes.
/// </summary>
[Title( "Volume" )]
[Icon( "deployed_code" )]
[Alias( "tools.volume-tool" )]
[Group( "8" )]
public sealed class VolumeTool : EditorTool
{
	[Hide] private readonly MeshTool _meshTool;

	public VolumeTool( MeshTool tool )
	{
		_meshTool = tool;
	}

	[Property, Title( "Volume Type" )]
	public VolumeKind VolumeType { get; set; } = VolumeKind.IndirectLight;

	[Property, Title( "Padding" ), Range( 0f, 256f )]
	public float Padding { get; set; } = 16.0f;

	[Property, Title( "Envmap Sub-Probes" ), Range( 1, 8 ), Step( 1 )]
	public Vector3Int SubProbes { get; set; } = new Vector3Int( 1, 1, 1 );

	public override void OnEnabled()
	{
		base.OnEnabled();
		AllowGameObjectSelection = false;
	}

	public override void OnUpdate()
	{
		// Let the user pick faces directly in this tab.
		var hover = MeshTrace.TraceFace( out var hitPosition );
		if ( hover.IsValid() )
		{
			DrawFaceOutline( hover, Color.Yellow.WithAlpha( 0.8f ) );

			if ( Gizmo.WasLeftMousePressed )
				PickFace( hover );
		}

		foreach ( var face in Selection.OfType<MeshFace>() )
		{
			if ( face.IsValid() )
				DrawFaceOutline( face, Color.Green );
		}

		if ( TryGetBounds( out var box ) )
			DrawPreview( box );
	}

	private void PickFace( MeshFace face )
	{
		var ctrl = Application.KeyboardModifiers.HasFlag( KeyboardModifiers.Ctrl );
		var shift = Application.KeyboardModifiers.HasFlag( KeyboardModifiers.Shift );

		using var scope = SceneEditorSession.Active.UndoScope( "Select Face" ).Push();

		if ( ctrl )
		{
			if ( Selection.Contains( face ) ) Selection.Remove( face );
			else Selection.Add( face );
		}
		else if ( shift )
		{
			Selection.Add( face );
		}
		else
		{
			Selection.Clear();
			Selection.Add( face );
		}
	}

	private void DrawFaceOutline( MeshFace face, Color color )
	{
		using ( Gizmo.Scope( "FaceOutline" ) )
		{
			Gizmo.Draw.IgnoreDepth = true;
			Gizmo.Draw.Color = color;
			Gizmo.Draw.LineThickness = 2;

			var mesh = face.Component.Mesh;
			foreach ( var edge in mesh.GetFaceEdges( face.Handle ) )
			{
				mesh.GetEdgeVertexPositions( edge, face.Transform, out var a, out var b );
				Gizmo.Draw.Line( a, b );
			}
		}
	}

	private void DrawPreview( BBox box )
	{
		using ( Gizmo.Scope( "VolumePreview" ) )
		{
			Gizmo.Draw.IgnoreDepth = true;
			Gizmo.Draw.Color = Color.Cyan.WithAlpha( 0.6f );
			Gizmo.Draw.LineBBox( box );

			Gizmo.Draw.Color = Color.Cyan.WithAlpha( 0.04f );
			Gizmo.Draw.SolidBox( box );

			if ( VolumeType == VolumeKind.EnvmapProbe )
				DrawProbeGrid( box );

			DimensionDisplay.DrawBounds( box );
		}
	}

	private Vector3Int ProbeCounts => new(
		Math.Max( 1, SubProbes.x ),
		Math.Max( 1, SubProbes.y ),
		Math.Max( 1, SubProbes.z ) );

	private void DrawProbeGrid( BBox box )
	{
		var counts = ProbeCounts;
		if ( counts.x <= 1 && counts.y <= 1 && counts.z <= 1 )
			return;

		var size = box.Size;
		var cell = new Vector3( size.x / counts.x, size.y / counts.y, size.z / counts.z );

		Gizmo.Draw.Color = Color.Cyan.WithAlpha( 0.3f );

		for ( int x = 0; x < counts.x; x++ )
		for ( int y = 0; y < counts.y; y++ )
		for ( int z = 0; z < counts.z; z++ )
		{
			var min = box.Mins + new Vector3( x * cell.x, y * cell.y, z * cell.z );
			Gizmo.Draw.LineBBox( new BBox( min, min + cell ) );
		}
	}

	private bool TryGetBounds( out BBox bounds )
	{
		var points = new List<Vector3>();

		foreach ( var face in Selection.OfType<MeshFace>() )
		{
			if ( !face.IsValid() )
				continue;

			foreach ( var p in face.Component.Mesh.GetFaceVertexPositions( face.Handle, face.Transform ) )
				points.Add( p );
		}

		if ( points.Count > 0 )
		{
			var box = BBox.FromPoints( points );
			bounds = new BBox( box.Mins - Padding, box.Maxs + Padding );
			return true;
		}

		BBox? acc = null;
		foreach ( var go in Selection.OfType<GameObject>() )
		{
			var gb = go.GetBounds();
			acc = acc.HasValue ? acc.Value.AddBBox( gb ) : gb;
		}

		if ( acc.HasValue )
		{
			bounds = new BBox( acc.Value.Mins - Padding, acc.Value.Maxs + Padding );
			return true;
		}

		bounds = default;
		return false;
	}

	public void CreateVolume()
	{
		if ( !TryGetBounds( out var box ) )
			return;

		if ( box.Size.Length < 0.01f )
			return;

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( $"Create {VolumeType}" )
			.WithGameObjectCreations()
			.Push() )
		{
			var counts = ProbeCounts;
			if ( VolumeType == VolumeKind.EnvmapProbe && (counts.x > 1 || counts.y > 1 || counts.z > 1) )
				CreateProbeGrid( box, counts );
			else
				CreateSingle( box );
		}
	}

	private void CreateSingle( BBox box )
	{
		var go = new GameObject( true, VolumeType.ToString() );
		go.WorldPosition = box.Center;

		ApplyVolume( go, BBox.FromPositionAndSize( 0, box.Size ) );

		go.MakeNameUnique();
		Selection.Set( go );
	}

	private void CreateProbeGrid( BBox box, Vector3Int counts )
	{
		var size = box.Size;
		var cell = new Vector3( size.x / counts.x, size.y / counts.y, size.z / counts.z );
		var local = BBox.FromPositionAndSize( 0, cell );

		var group = new GameObject( true, "Envmap Probes" );
		group.MakeNameUnique();

		for ( int x = 0; x < counts.x; x++ )
		for ( int y = 0; y < counts.y; y++ )
		for ( int z = 0; z < counts.z; z++ )
		{
			var min = box.Mins + new Vector3( x * cell.x, y * cell.y, z * cell.z );

			var go = new GameObject( true, "Envmap Probe" );
			go.SetParent( group );
			go.WorldPosition = min + cell * 0.5f;
			go.Components.Create<EnvmapProbe>().Bounds = local;
			go.MakeNameUnique();
		}

		Selection.Set( group );
	}

	private void ApplyVolume( GameObject go, BBox local )
	{
		switch ( VolumeType )
		{
			case VolumeKind.IndirectLight:
				go.Components.Create<IndirectLightVolume>().Bounds = local;
				break;

			case VolumeKind.EnvmapProbe:
				go.Components.Create<EnvmapProbe>().Bounds = local;
				break;

			case VolumeKind.VolumetricFog:
				go.Components.Create<VolumetricFogVolume>().Bounds = local;
				break;

			case VolumeKind.PostProcess:
				go.Components.Create<PostProcessVolume>().SceneVolume = new SceneVolume
				{
					Type = SceneVolume.VolumeTypes.Box,
					Box = local
				};
				break;
		}
	}

	public override Widget CreateToolSidebar()
	{
		var widget = new ToolSidebarWidget();
		widget.AddTitle( "Volume", "deployed_code" );

		var group = widget.AddGroup( "Create Volume" );

		var sheet = new ControlSheet();
		sheet.AddObject( this.GetSerialized(), p =>
			p.Name is nameof( VolumeType ) or nameof( Padding ) or nameof( SubProbes ) );
		group.Add( sheet );

		widget.CreateButton( "Create Volume", "add_box", "", CreateVolume, true, group );

		group.Add( new Label { Text = "Click faces to size the volume." } );

		widget.Layout.AddStretchCell();
		return widget;
	}
}
