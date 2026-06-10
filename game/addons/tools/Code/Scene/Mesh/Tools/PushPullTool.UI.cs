namespace Editor.MeshEditor;

partial class PushPullTool
{
	public override Widget CreateToolSidebar()
	{
		return new PushPullToolWidget( this );
	}

	public class PushPullToolWidget : ToolSidebarWidget
	{
		readonly PushPullTool _tool;

		public PushPullToolWidget( PushPullTool tool ) : base()
		{
			_tool = tool;

			AddTitle( "Push / Pull", "open_in_full" );

			var group = AddGroup( "How to use" );
			group.Add( new Label { Text = "Hover a face, drag along its normal." } );
			group.Add( new Label { Text = "Out = extrude, in = recess." } );
			group.Add( new Label { Text = "Push past the back wall to cut a hole." } );

			{
				var row = Layout.AddRow();
				row.Spacing = 4;

				var done = new Button( "Done", "done" );
				done.Clicked = () => _tool.Cancel();
				row.Add( done );
			}

			Layout.AddStretchCell();

			AddShortcuts( ("Finish", "Esc") );
		}
	}
}
