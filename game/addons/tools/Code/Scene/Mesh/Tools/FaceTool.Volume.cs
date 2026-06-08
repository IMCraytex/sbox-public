namespace Editor.MeshEditor;

/// <summary>
/// Types of volume/probe component the Face tool can spawn from the selected faces.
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

partial class FaceTool
{
	/// <summary>
	/// Which volume component the "Create Volume" action will spawn.
	/// </summary>
	[Property, Title( "Volume Type" )]
	public VolumeKind VolumeType { get; set; } = VolumeKind.IndirectLight;

	/// <summary>
	/// Extra padding added to each side of the selection bounds before creating the volume.
	/// </summary>
	[Property, Title( "Padding" )]
	public Vector3 VolumePadding { get; set; } = new Vector3( 16.0f );

	/// <summary>
	/// When true, draws a live preview box of the volume that would be created from the current selection.
	/// </summary>
	public bool VolumePreview { get; set; } = false;

	private bool TryGetVolumeBounds( out BBox bounds )
	{
		var points = new List<Vector3>();

		foreach ( var face in Selection.OfType<MeshFace>() )
		{
			if ( !face.IsValid() )
				continue;

			foreach ( var p in face.Component.Mesh.GetFaceVertexPositions( face.Handle, face.Transform ) )
				points.Add( p );
		}

		if ( points.Count == 0 )
		{
			bounds = default;
			return false;
		}

		var box = BBox.FromPoints( points );
		bounds = new BBox( box.Mins - VolumePadding, box.Maxs + VolumePadding );
		return true;
	}

	/// <summary>
	/// Draws the padded selection bounds so the user can judge the volume before committing.
	/// Called from <see cref="OnUpdate"/>.
	/// </summary>
	private void DrawVolumePreview()
	{
		if ( !VolumePreview )
			return;

		if ( !TryGetVolumeBounds( out var box ) )
			return;

		if ( box.Size.Length < 0.01f )
			return;

		using ( Gizmo.Scope( "VolumePreview" ) )
		{
			Gizmo.Draw.IgnoreDepth = true;
			Gizmo.Draw.Color = Color.Cyan.WithAlpha( 0.6f );
			Gizmo.Draw.LineBBox( box );

			Gizmo.Draw.Color = Color.Cyan.WithAlpha( 0.05f );
			Gizmo.Draw.SolidBox( box );

			DimensionDisplay.DrawBounds( box );
		}
	}

	/// <summary>
	/// Builds an AABB from the selected faces (plus padding) and spawns the chosen volume component centered on it.
	/// </summary>
	public void CreateVolume()
	{
		if ( !TryGetVolumeBounds( out var box ) )
			return;

		if ( box.Size.Length < 0.01f )
			return;

		var local = BBox.FromPositionAndSize( 0, box.Size );

		using var scope = SceneEditorSession.Scope();

		using ( SceneEditorSession.Active.UndoScope( $"Create {VolumeType} Volume" )
			.WithGameObjectCreations()
			.Push() )
		{
			var go = new GameObject( true, VolumeType.ToString() );
			go.WorldPosition = box.Center;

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
				{
					var pp = go.Components.Create<PostProcessVolume>();
					pp.SceneVolume = new SceneVolume
					{
						Type = SceneVolume.VolumeTypes.Box,
						Box = local
					};
					break;
				}
			}

			go.MakeNameUnique();

			Selection.Clear();
			Selection.Add( go );
		}
	}
}
