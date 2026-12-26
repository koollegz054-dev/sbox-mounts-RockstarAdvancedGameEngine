using System.IO;

namespace RageMounts.Core;

/// <summary>Source data didn't match the layout a reader expects. Nothing outside the source buffer was touched.</summary>
internal sealed class RageFormatException : IOException
{
	public RageFormatException( string message ) : base( message ) { }
}
