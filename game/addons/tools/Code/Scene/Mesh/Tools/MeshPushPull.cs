using HalfEdgeMesh;

namespace Editor.MeshEditor;

/// <summary>
/// Shared push/pull core used by the Push/Pull tool and the Rectangle tool. One place for: extrude vs. slide
/// (so coplanar-bounded faces recess cleanly while box faces stretch their neighbours), and a welded through-cut
/// when a face is pushed past the opposite surface. Everything is recomputed per call, so repeated pushes behave
/// consistently.
/// </summary>
public static class MeshPushPull
{
	/// <summary>Distance to the nearest surface directly behind the face along its normal, or 0 if none (open/single-sided).</summary>
	public static float WallThickness( PolygonMesh mesh, FaceHandle face )
	{
		if ( !face.IsValid )
			return 0.0f;

		mesh.ComputeFaceNormal( face, out var n );
		return RaycastBackDepth( mesh, mesh.GetFaceCenter( face ), n );
	}

	/// <summary>True if a neighbouring face is (roughly) coplanar — meaning a push should extrude rather than slide.</summary>
	public static bool HasCoplanarNeighbour( PolygonMesh mesh, FaceHandle face )
	{
		if ( !face.IsValid )
			return false;

		mesh.ComputeFaceNormal( face, out var n );

		foreach ( var edge in mesh.GetFaceEdges( face ) )
		{
			mesh.GetFacesConnectedToEdge( edge, out var a, out var b );
			var neighbour = a == face ? b : a;
			if ( !neighbour.IsValid )
				continue;

			mesh.ComputeFaceNormal( neighbour, out var nn );
			if ( MathF.Abs( Vector3.Dot( n, nn ) ) > 0.999f )
				return true;
		}

		return false;
	}

	/// <summary>True if pushing <paramref name="face"/> by <paramref name="distance"/> should cut a hole through.</summary>
	public static bool WouldCutThrough( PolygonMesh mesh, FaceHandle face, float distance )
	{
		if ( distance >= 0 || !HasCoplanarNeighbour( mesh, face ) )
			return false;

		var thickness = WallThickness( mesh, face );
		return thickness >= 1.0f && -distance >= thickness - 0.01f;
	}

	/// <summary>
	/// Push/pull a single face by <paramref name="distance"/> along its normal. Returns the resulting face(s).
	/// </summary>
	public static void Apply( MeshComponent component, FaceHandle face, float distance, bool allowThrough, out List<FaceHandle> result )
	{
		result = new List<FaceHandle>();

		var mesh = component.Mesh;
		if ( !face.IsValid )
			return;

		mesh.ComputeFaceNormal( face, out var n );
		var coplanar = HasCoplanarNeighbour( mesh, face );

		// Through-cut: only for a face bounded by coplanar wall (a window-style opening), pushed past the back.
		if ( allowThrough && distance < 0 && coplanar )
		{
			var thickness = WallThickness( mesh, face );
			if ( thickness >= 1.0f && -distance >= thickness - 0.01f )
			{
				if ( mesh.CutHoleThroughFace( face, out _ ) )
					WeldCoincident( mesh );

				return;
			}
		}

		if ( coplanar )
		{
			// Extrude: clean recess / bump with reveal walls.
			mesh.ExtrudeFaces( [face], out result, out _, n * distance );
		}
		else
		{
			// Slide: drag the face's vertices so connected (transverse) faces stretch to follow.
			mesh.GetVerticesConnectedToFace( face, out var verts );
			foreach ( var vertex in verts )
				mesh.SetVertexPosition( vertex, mesh.GetVertexPosition( vertex ) + n * distance );

			result.Add( face );
		}
	}

	/// <summary>Merges coincident vertices left behind by a through-cut so the opening is one welded manifold.</summary>
	static void WeldCoincident( PolygonMesh mesh )
	{
		mesh.MergeVerticesWithinDistance( mesh.VertexHandles.ToList(), 0.1f, false, true, out _ );
	}

	static float RaycastBackDepth( PolygonMesh mesh, Vector3 origin, Vector3 n )
	{
		var best = float.MaxValue;

		foreach ( var face in mesh.FaceHandles )
		{
			mesh.ComputeFaceNormal( face, out var fn );
			var denom = Vector3.Dot( fn, -n );
			if ( denom <= 0.001f )
				continue;

			var verts = mesh.GetFaceVertexPositions( face, Transform.Zero ).ToArray();
			if ( verts.Length < 3 )
				continue;

			var t = Vector3.Dot( fn, verts[0] - origin ) / denom;
			if ( t <= 0.5f || t >= best )
				continue;

			if ( PointInPolygon( verts, origin + (-n) * t, fn ) )
				best = t;
		}

		return best < float.MaxValue ? best : 0.0f;
	}

	static bool PointInPolygon( Vector3[] verts, Vector3 point, Vector3 normal )
	{
		var u = (MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Right).Cross( normal ).Normal;
		var v = normal.Cross( u );

		var p = new Vector2( point.Dot( u ), point.Dot( v ) );
		var poly = verts.Select( x => new Vector2( x.Dot( u ), x.Dot( v ) ) ).ToArray();

		var inside = false;
		for ( int i = poly.Length - 1, j = 0; j < poly.Length; i = j++ )
		{
			if ( ((poly[i].y > p.y) != (poly[j].y > p.y)) &&
				 (p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y + 1e-20f) + poly[i].x) )
			{
				inside = !inside;
			}
		}

		return inside;
	}
}
