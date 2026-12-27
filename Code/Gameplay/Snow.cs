using RageMounts.Core;
using RageMounts.Core.World;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>
/// Where there's snow. RDR1 lays it over whatever is level enough, by a picture of the whole map, in the parts of it where it
/// always snows. The shaders do that; this only says where and how much.
/// </summary>
internal static class Snow
{
	/// <summary>How much further it goes than the snow that's falling, as there's some on the mountains around.</summary>
	const float Beyond = 1.8f;

	/// <param name="everywhere">How much there is on the rest of the map, from 0 to 1.</param>
	public static void Lie( Scene scene, RageGameMount game, float everywhere = 0 )
	{
		if ( !scene.IsValid() || game?.Snow is null ) return;
		var zone = game.WeatherZones.FirstOrDefault( x => x.Weather == "snowy" );
		scene.RenderAttributes.Set( "RageSnowZone", zone is null ? default : new Vector4( zone.Middle.X, zone.Middle.Z, zone.Until, zone.Until * Beyond ) );
		scene.RenderAttributes.Set( "RageSnowing", everywhere );
	}

	/// <summary>Which place a cutscene's stage stands for.</summary>
	public static void Stage( Scene scene, RVec3 place ) => scene?.RenderAttributes.Set( "RageSnowStage", new Vector4( place.X, place.Z, 0, 0 ) );
}
