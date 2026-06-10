using HalfEdgeMesh;

namespace Sandbox;

partial class PolygonMesh
{
	struct FaceCutterEdgeResult( HalfEdgeHandle edge, bool isNew )
	{
		public HalfEdgeHandle Edge = edge;
		public bool IsNew = isNew;
	}

	enum SideType
	{
		Front,
		Back,
		On
	};

	class FaceCutter( PolygonMesh pMesh, FaceHandle face, Plane planeInMeshSpace, List<FaceCutterEdgeResult> outNewEdges, List<FaceHandle> outResultFaces )
	{
		public PolygonMesh Mesh = pMesh;
		public FaceHandle FaceToCut = face;
		public int VertexCount;

		public Plane CutPlane = planeInMeshSpace;
		public Plane FacePlane;

		public struct CrossingPoint
		{
			public VertexHandle Vertex;
			public float DistanceFromSortPlane;
		}

		public List<CrossingPoint> CrossingPoints = [];

		public VertexHandle[] FaceVertices;
		public Vector3[] VertexPositions;

		public float[] Distances;
		public SideType[] Sides;
		public int[] VertexSideCounts = new int[3];

		public List<FaceCutterEdgeResult> NewEdges = outNewEdges;
		public List<FaceHandle> ResultFaces = outResultFaces;

		public SideType Cut( bool removeFacesBehindPlane )
		{
			InitData();
			ClassifyPoints();

			SideType nResultSide;
			if ( VertexSideCounts[(int)SideType.Front] == 0 && VertexSideCounts[(int)SideType.Back] == 0 )
			{
				nResultSide = VertexCount == 0 ? SideType.Front : FacePlane.Normal.Dot( CutPlane.Normal ) > 0 ? SideType.Back : SideType.Front;
			}
			else if ( VertexSideCounts[(int)SideType.Front] == 0 )
			{
				nResultSide = SideType.Back;
			}
			else if ( VertexSideCounts[(int)SideType.Back] == 0 )
			{
				nResultSide = SideType.Front;
			}
			else
			{
				GenerateCrossingPoints();
				SortCrossingPoints();
				BuildNewEdges( removeFacesBehindPlane );
				nResultSide = SideType.On;
			}

			if ( nResultSide != SideType.On )
			{
				if ( (nResultSide == SideType.Back) && removeFacesBehindPlane )
				{
					Mesh.Topology.RemoveFace( FaceToCut, true );
				}
				else
				{
					ResultFaces?.Add( FaceToCut );
				}
			}

			return nResultSide;
		}

		void InitData()
		{
			Mesh.GetFacePlane( FaceToCut, Transform.Zero, out FacePlane );
			Mesh.GetVerticesConnectedToFace( FaceToCut, out FaceVertices );

			VertexCount = FaceVertices.Length;
			VertexPositions = new Vector3[VertexCount];

			for ( var i = 0; i < VertexCount; ++i )
			{
				Mesh.GetVertexPosition( FaceVertices[i], Transform.Zero, out VertexPositions[i] );
			}
		}

		void ClassifyPoints()
		{
			Distances = new float[VertexCount];
			Sides = new SideType[VertexCount];
			VertexSideCounts[(int)SideType.Front] = 0;
			VertexSideCounts[(int)SideType.Back] = 0;
			VertexSideCounts[(int)SideType.On] = 0;

			const float eps = 0.001f;

			for ( var i = 0; i < VertexCount; i++ )
			{
				var distance = CutPlane.GetDistance( VertexPositions[i] );
				Distances[i] = distance;

				if ( distance > eps )
				{
					Sides[i] = SideType.Front;
					VertexSideCounts[(int)SideType.Front]++;
				}
				else if ( distance < -eps )
				{
					Sides[i] = SideType.Back;
					VertexSideCounts[(int)SideType.Back]++;
				}
				else
				{
					Sides[i] = SideType.On;
					VertexSideCounts[(int)SideType.On]++;
				}
			}
		}

		void GenerateCrossingPoints()
		{
			Plane sortPlane = default;

			Assert.True( CrossingPoints.Count == 0 );
			CrossingPoints.Clear();
			CrossingPoints.EnsureCapacity( VertexCount );

			for ( var i = 0; i < VertexCount; ++i )
			{
				var splitVert = VertexHandle.Invalid;

				var curSide = Sides[i];
				var nextSide = Sides[(i + 1) % VertexCount];

				if ( curSide == SideType.On )
				{
					splitVert = FaceVertices[i];
				}
				else if ( (curSide != nextSide) && (nextSide != SideType.On) )
				{
					var curVert = FaceVertices[i];
					var nextVert = FaceVertices[(i + 1) % VertexCount];
					var fraction = Distances[i] / (Distances[i] - Distances[(i + 1) % VertexCount]);

					if ( Mesh.AddVertexToEdge( curVert, nextVert, fraction, out splitVert ) == false )
					{
						var crossingPointCount = CrossingPoints.Count;
						for ( int pointIndex = 0; pointIndex < crossingPointCount; ++pointIndex )
						{
							var vertex = CrossingPoints[pointIndex].Vertex;
							if ( (Mesh.FindEdgeConnectingVertices( vertex, curVert ) != HalfEdgeHandle.Invalid) &&
								 (Mesh.FindEdgeConnectingVertices( vertex, nextVert ) != HalfEdgeHandle.Invalid) )
							{
								splitVert = vertex;
								break;
							}
						}
					}

					Assert.True( splitVert != VertexHandle.Invalid );
				}

				if ( splitVert != VertexHandle.Invalid )
				{
					Mesh.GetVertexPosition( splitVert, Transform.Zero, out var vertexPosition );

					var crossingPointIndex = CrossingPoints.Count;
					CrossingPoints.Add( new CrossingPoint { Vertex = splitVert, DistanceFromSortPlane = 0 } );

					if ( crossingPointIndex == 0 )
					{
						var sortNormal = CutPlane.Normal.Cross( FacePlane.Normal );
						sortPlane = new Plane( vertexPosition, sortNormal );
					}
					else
					{
						var point = CrossingPoints[crossingPointIndex];
						point.DistanceFromSortPlane = sortPlane.GetDistance( vertexPosition );
						CrossingPoints[crossingPointIndex] = point;
					}
				}
			}
		}

		void SortCrossingPoints()
		{
			CrossingPoints.Sort( ( a, b ) => a.DistanceFromSortPlane.CompareTo( b.DistanceFromSortPlane ) );
		}

		void BuildNewEdges( bool bRemoveFacesBehindPlane )
		{
			List<FaceHandle> facesToConsider = [];
			List<bool> facesToConsiderKeepFlag = [];

			int nCrossings = CrossingPoints.Count;

			facesToConsider.Add( FaceToCut );
			facesToConsiderKeepFlag.Add( true );

			for ( int i = 0; i < (nCrossings - 1); ++i )
			{
				var vertexA = CrossingPoints[i].Vertex;
				var vertexB = CrossingPoints[i + 1].Vertex;

				if ( vertexA == vertexB ) continue;

				var index = Mesh.Topology.FindFaceInSetSharedByVertices( vertexA, vertexB, facesToConsider );
				if ( index == -1 ) continue;

				var faceToSplit = facesToConsider[index];
				Assert.True( faceToSplit != FaceHandle.Invalid );

				var newEdge = HalfEdgeHandle.Invalid;
				var wasAdded = false;

				if ( Mesh.IsLineBetweenVerticesInsideFace( faceToSplit, vertexA, vertexB ) )
				{
					if ( Mesh.AddEdgeToFace( faceToSplit, vertexA, vertexB, out newEdge ) )
					{
						wasAdded = true;
					}
				}

				if ( !wasAdded )
				{
					newEdge = Mesh.FindEdgeConnectingVertices( vertexA, vertexB );
					if ( newEdge != HalfEdgeHandle.Invalid )
					{
						NewEdges?.Add( new FaceCutterEdgeResult( newEdge, false ) );
					}
					continue;
				}

				Mesh.GetFacesConnectedToEdge( newEdge, out var faceA, out var faceB );

				FaceHandle otherFace = faceA == faceToSplit ? faceB : faceA;
				facesToConsiderKeepFlag[index] = true;
				facesToConsider.Add( otherFace );
				facesToConsiderKeepFlag.Add( false );

				NewEdges?.Add( new FaceCutterEdgeResult( newEdge, true ) );
			}

			Assert.True( facesToConsider.Count == facesToConsiderKeepFlag.Count );

			var totalFaceCount = facesToConsider.Count;
			var resultFaceCount = facesToConsider.Count;

			if ( bRemoveFacesBehindPlane )
			{
				resultFaceCount = 0;
				for ( int i = 0; i < totalFaceCount; ++i )
				{
					if ( !facesToConsiderKeepFlag[i] )
					{
						Mesh.Topology.RemoveFace( facesToConsider[i], true );
						facesToConsider[i] = FaceHandle.Invalid;
					}
					else
					{
						++resultFaceCount;
					}
				}
			}

			if ( ResultFaces is not null )
			{
				ResultFaces.EnsureCapacity( ResultFaces.Count + resultFaceCount );
				for ( int faceIndex = 0; faceIndex < totalFaceCount; ++faceIndex )
				{
					var face = facesToConsider[faceIndex];
					if ( face != FaceHandle.Invalid )
					{
						ResultFaces.Add( face );
					}
				}
			}
		}
	}

	public void ClipFacesByPlaneAndCap( IReadOnlyList<FaceHandle> faces, Plane planeInMeshSpace, bool removeFacesBehindPlane, bool attemptToCap, List<HalfEdgeHandle> outNewEdges = null, List<FaceHandle> outCapFaces = null )
	{
		int faceCount = faces.Count;

		List<FaceCutterEdgeResult> resultEdges = [];

		for ( int faceIndex = 0; faceIndex < faceCount; ++faceIndex )
		{
			if ( IsFaceInMesh( faces[faceIndex] ) == false ) continue;

			var cutter = new FaceCutter( this, faces[faceIndex], planeInMeshSpace, resultEdges, null );
			cutter.Cut( removeFacesBehindPlane );
		}

		var edgeCount = resultEdges.Count;

		if ( attemptToCap )
		{
			for ( int i = 0; i < edgeCount; ++i )
			{
				CreateFaceInEdgeLoop( resultEdges[i].Edge, out var newFace );
				if ( (newFace != FaceHandle.Invalid) && (outCapFaces is not null) )
				{
					outCapFaces.Add( newFace );
				}
			}
		}

		if ( outNewEdges is not null )
		{
			outNewEdges.Clear();
			outNewEdges.EnsureCapacity( edgeCount );

			for ( int edgeIndex = 0; edgeIndex < edgeCount; ++edgeIndex )
			{
				if ( resultEdges[edgeIndex].IsNew )
				{
					outNewEdges.Add( resultEdges[edgeIndex].Edge );
				}
			}
		}

		IsDirty = true;
	}

	/// <summary>
	/// Splits a convex rectangle (four coplanar points lying inside <paramref name="hFace"/>) out of a face so it
	/// becomes its own face surrounded by border faces, without using any boolean operation. The rectangle is carved
	/// as the intersection of four perpendicular plane cuts, so it works on quads and n-gons and leaves clean topology.
	/// Returns the inner rectangle face, or <see cref="FaceHandle.Invalid"/> if the rectangle could not be carved.
	/// The new faces inherit the source face's material and texture projection. The caller is responsible for
	/// wrapping this in an undo scope; this method marks the mesh dirty but does not rebuild texture coordinates.
	/// </summary>
	/// <param name="hFace">Face to carve the rectangle out of.</param>
	/// <param name="rectPoints">Four mesh-space points, coplanar with the face and lying inside it, in perimeter order.</param>
	/// <param name="outBorderFaces">Optional list that receives the surrounding border faces created by the cuts.</param>
	public FaceHandle SplitInteriorRectFromFace( FaceHandle hFace, IReadOnlyList<Vector3> rectPoints, List<FaceHandle> outBorderFaces = null )
	{
		if ( rectPoints is null || rectPoints.Count != 4 )
			return FaceHandle.Invalid;

		return SplitConvexRegionFromFace( hFace, rectPoints, outBorderFaces );
	}

	/// <summary>
	/// Carves a convex polygon (three or more coplanar points lying inside <paramref name="hFace"/>) out of a face
	/// as the intersection of one perpendicular plane cut per polygon edge. Works on quads and n-gons.
	/// </summary>
	public FaceHandle SplitConvexRegionFromFace( FaceHandle hFace, IReadOnlyList<Vector3> points, List<FaceHandle> outBorderFaces = null )
	{
		if ( points is null || points.Count < 3 )
			return FaceHandle.Invalid;

		if ( IsFaceInMesh( hFace ) == false )
			return FaceHandle.Invalid;

		var count = points.Count;

		// Reject degenerate polygons (zero-length edges).
		var regionCenter = Vector3.Zero;
		for ( int i = 0; i < count; ++i )
		{
			regionCenter += points[i];
			if ( points[i].Distance( points[(i + 1) % count] ) < 0.01f )
				return FaceHandle.Invalid;
		}
		regionCenter /= count;

		ComputeFaceNormal( hFace, out var faceNormal );

		// Every corner must lie inside the face, otherwise the cuts would carve geometry that doesn't exist.
		for ( int i = 0; i < count; ++i )
		{
			if ( !IsPointInsideFace( hFace, points[i], faceNormal ) )
				return FaceHandle.Invalid;
		}

		var current = hFace;
		var newEdges = new List<HalfEdgeHandle>();

		for ( int i = 0; i < count; ++i )
		{
			var a = points[i];
			var b = points[(i + 1) % count];

			var edgeDir = (b - a).Normal;
			var planeNormal = faceNormal.Cross( edgeDir ).Normal;

			// Orient the plane so its positive side faces the region's interior.
			if ( Vector3.Dot( planeNormal, regionCenter - a ) < 0.0f )
				planeNormal = -planeNormal;

			var plane = new Plane( planeNormal, Vector3.Dot( planeNormal, a ) );

			newEdges.Clear();
			ClipFacesByPlaneAndCap( [current], plane, removeFacesBehindPlane: false, attemptToCap: false, newEdges );

			// The cut splits 'current' in two; keep the half that still contains the region's center.
			var center = FindFaceContainingPoint( newEdges, current, regionCenter, faceNormal );
			if ( center == FaceHandle.Invalid )
				return FaceHandle.Invalid;

			current = center;
		}

		if ( outBorderFaces is not null )
		{
			// Border faces are every face touched by the cut edges except the inner rectangle.
			var seen = new HashSet<FaceHandle>();
			foreach ( var edge in newEdges )
			{
				Topology.GetFacesConnectedToFullEdge( edge, out var fa, out var fb );
				if ( fa.IsValid && fa != current && seen.Add( fa ) ) outBorderFaces.Add( fa );
				if ( fb.IsValid && fb != current && seen.Add( fb ) ) outBorderFaces.Add( fb );
			}
		}

		IsDirty = true;

		return current;
	}

	/// <summary>
	/// Among the faces adjacent to the freshly-cut edges (and the face that was cut), returns the one that contains
	/// the given point in the face plane. Used to track the rectangle interior across successive plane cuts.
	/// </summary>
	private FaceHandle FindFaceContainingPoint( IReadOnlyList<HalfEdgeHandle> cutEdges, FaceHandle cutFace, Vector3 point, Vector3 normal )
	{
		var candidates = new List<FaceHandle>();
		if ( cutFace.IsValid && IsFaceInMesh( cutFace ) )
			candidates.Add( cutFace );

		foreach ( var edge in cutEdges )
		{
			Topology.GetFacesConnectedToFullEdge( edge, out var fa, out var fb );
			if ( fa.IsValid && !candidates.Contains( fa ) ) candidates.Add( fa );
			if ( fb.IsValid && !candidates.Contains( fb ) ) candidates.Add( fb );
		}

		foreach ( var face in candidates )
		{
			if ( IsPointInsideFace( face, point, normal ) )
				return face;
		}

		return FaceHandle.Invalid;
	}

	/// <summary>
	/// 2D point-in-polygon test for a point projected onto the face plane.
	/// </summary>
	private bool IsPointInsideFace( FaceHandle hFace, Vector3 point, Vector3 normal )
	{
		var verts = GetFaceVertexPositions( hFace, Transform.Zero ).ToArray();
		if ( verts.Length < 3 )
			return false;

		var u = (MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Right).Cross( normal ).Normal;
		var v = normal.Cross( u );

		var p = new Vector2( point.Dot( u ), point.Dot( v ) );
		var poly = new Vector2[verts.Length];
		for ( int i = 0; i < verts.Length; ++i )
			poly[i] = new Vector2( verts[i].Dot( u ), verts[i].Dot( v ) );

		var inside = false;
		for ( int i = poly.Length - 1, j = 0; j < poly.Length; i = j++ )
		{
			if ( ((poly[i].y > p.y) != (poly[j].y > p.y)) &&
				 (p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) /
				 (poly[j].y - poly[i].y + 1e-20f) + poly[i].x) )
			{
				inside = !inside;
			}
		}

		return inside;
	}

	/// <summary>
	/// Pushes <paramref name="frontFace"/> inward along its normal until it reaches the opposing wall, cutting a clean
	/// hole right through the mesh. The face's outline becomes the opening; the matching area is removed from the
	/// opposite face and the gap between them is walled with jamb faces. Use after carving a window opening with
	/// <see cref="SplitInteriorRectFromFace"/>, or on any face to punch straight through a solid.
	/// Returns false if there is no opposing wall (in which case nothing is changed).
	/// </summary>
	public bool CutHoleThroughFace( FaceHandle frontFace, out List<FaceHandle> connectingFaces )
	{
		connectingFaces = [];

		if ( IsFaceInMesh( frontFace ) == false )
			return false;

		ComputeFaceNormal( frontFace, out var normal );

		var frontCorners = GetFaceVertexPositions( frontFace, Transform.Zero ).ToArray();
		if ( frontCorners.Length < 3 )
			return false;

		var center = GetFaceCenter( frontFace );

		if ( !TryFindOppositeFace( frontFace, normal, center, out var backFace, out var thickness ) )
			return false;

		GetFacePlane( backFace, Transform.Zero, out var backPlane );

		// Project the front opening onto the back face plane along the push direction.
		var backPoints = new List<Vector3>( frontCorners.Length );
		foreach ( var corner in frontCorners )
		{
			if ( !ProjectPointOntoPlane( corner, -normal, backPlane, out var hit ) )
				return false;

			backPoints.Add( hit );
		}

		// Carve the matching opening out of the back face. If the projection spans the whole back face the split
		// fails and we just remove the entire back face instead.
		var backInner = SplitConvexRegionFromFace( backFace, backPoints );
		if ( !backInner.IsValid )
			backInner = backFace;

		// Extrude the front opening inward to meet the back face, building the jamb (reveal) walls.
		ExtrudeFaces( [frontFace], out var movedFaces, out var jambFaces, -normal * thickness );
		connectingFaces.AddRange( jambFaces );

		// Remove the two coincident caps to open the tunnel through.
		var toRemove = new List<FaceHandle>( movedFaces ) { backInner };
		RemoveFaces( toRemove );

		IsDirty = true;

		return true;
	}

	/// <summary>
	/// Distance from <paramref name="face"/> to the nearest opposing wall along its normal, if one exists.
	/// Useful for deciding whether a push/pull drag has gone "all the way through".
	/// </summary>
	public bool TryGetWallThickness( FaceHandle face, out float thickness )
	{
		thickness = 0.0f;

		if ( IsFaceInMesh( face ) == false )
			return false;

		ComputeFaceNormal( face, out var normal );
		return TryFindOppositeFace( face, normal, GetFaceCenter( face ), out _, out thickness );
	}

	/// <summary>
	/// Finds the nearest face that roughly opposes <paramref name="frontFace"/> and that the face center projects into
	/// when travelling inward along -normal. Returns the distance to it in <paramref name="distance"/>.
	/// </summary>
	private bool TryFindOppositeFace( FaceHandle frontFace, Vector3 normal, Vector3 center, out FaceHandle backFace, out float distance )
	{
		backFace = FaceHandle.Invalid;
		distance = 0.0f;

		var best = float.MaxValue;

		foreach ( var face in FaceHandles )
		{
			if ( face == frontFace )
				continue;

			ComputeFaceNormal( face, out var faceNormal );
			if ( Vector3.Dot( faceNormal, normal ) > -0.5f )
				continue;

			GetFacePlane( face, Transform.Zero, out var plane );

			if ( !ProjectPointOntoPlane( center, -normal, plane, out var hit ) )
				continue;

			var t = Vector3.Dot( hit - center, -normal );
			if ( t <= 0.01f )
				continue;

			if ( !IsPointInsideFace( face, hit, faceNormal ) )
				continue;

			if ( t < best )
			{
				best = t;
				backFace = face;
			}
		}

		distance = best;
		return backFace.IsValid;
	}

	/// <summary>
	/// Intersects the ray (origin + t*dir) with the plane. Returns false if the ray is parallel to the plane.
	/// </summary>
	private static bool ProjectPointOntoPlane( Vector3 origin, Vector3 dir, Plane plane, out Vector3 hit )
	{
		hit = origin;

		var denom = Vector3.Dot( plane.Normal, dir );
		if ( MathF.Abs( denom ) < 1e-5f )
			return false;

		var t = (plane.Distance - Vector3.Dot( plane.Normal, origin )) / denom;
		hit = origin + dir * t;
		return true;
	}
}
