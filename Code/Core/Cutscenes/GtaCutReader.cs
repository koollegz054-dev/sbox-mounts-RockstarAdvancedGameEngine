using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Cutscenes;

/// <summary>Reads GTA IV's .cut files: tagged text blocks, with one SECTION_START/SECTION_END group per camera set-up.</summary>
internal static class GtaCutReader
{
	public static CutsceneDescription Read( byte[] file, string name )
	{
		var result = new CutsceneDescription { Name = name };
		var flags = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var clothes = new List<(float Time, int Actor, int Slot, PedPiece Piece)>();
		var props = new List<(int Actor, int Which, int Where)>();
		var closed = new List<(RVec3 Min, RVec3 Max)>();
		CutsceneSection section = null;
		string tag = null;
		var time = 0f;

		foreach ( var raw in Encoding.Latin1.GetString( file ).Split( '\n' ) )
		{
			var line = raw.Trim();
			if ( line.Length == 0 || line[0] == '#' ) continue;
			if ( line[0] == '[' && line.IndexOf( ']' ) is var end and > 0 )
			{
				var word = line[1..end].ToUpperInvariant();
				if ( word == "SECTION_START" ) { section = new CutsceneSection(); tag = null; }
				else if ( word == "SECTION_END" )
				{
					if ( section is not null ) { section.Start = time; time += section.Duration; result.Sections.Add( section ); }
					section = null; tag = null;
				}
				else tag = word[0] == '/' ? null : word;
				continue;
			}
			// Archive padding follows the last section
			if ( tag is null ) continue;
			var v = line.Split( [' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries );
			if ( tag is "TIME_OF_DAY" or "TIMEOFDAY" or "CLOCK" )
			{
				var clock = line.Split( [' ', '\t', ',', ':'], StringSplitOptions.RemoveEmptyEntries );
				if ( clock.Length > 0 && float.TryParse( clock[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var hours ) && hours is >= 0 and < 24 )
				{
					var hour = hours + (clock.Length > 1 ? Math.Clamp( F( clock, 1 ), 0, 59 ) / 60 : 0);
					result.Skies.Add( new( time, time, hour, hour, 0 ) );
				}
				continue;
			}
			if ( tag == "WEATHER" && v.Length > 0 ) { result.Skies.Add( new( time, time, 0, 0, RageHash.Of( v[0].ToLowerInvariant() ) ) ); continue; }
			// Clothes are listed before the first section, for the whole scene
			if ( tag == "VARIATION" ) { if ( v.Length >= 3 ) clothes.Add( (F( v, 4 ) / 1000f, I( v, 0 ), I( v, 1 ), new PedPiece( I( v, 2 ), I( v, 3 ) )) ); continue; }
			if ( tag == "PROPS" ) { if ( v.Length >= 3 ) props.Add( (I( v, 0 ), I( v, 1 ), I( v, 2 )) ); continue; }
			if ( tag == "BLOCKING_BOUNDS" ) { if ( v.Length >= 13 ) closed.Add( Box( v ) ); continue; }
			if ( section is null ) { if ( tag == "FLAGS" ) flags.Add( v[0] ); continue; }
			Section( section, tag, v );
		}

		if ( result.Sections.Count == 0 ) throw new RageFormatException( $"{name}: no cutscene sections" );
		foreach ( var actor in result.Sections.SelectMany( x => x.Actors ) )
		{
			// The game plays these in whatever the player has on. Here that's always what he starts the story in.
			if ( actor.Model == "player" ) continue;
			actor.Clothes.AddRange( clothes.Where( x => x.Actor == actor.Index ).Select( x => (x.Time, x.Slot, x.Piece) ) );
			actor.Props.AddRange( props.Where( x => x.Actor == actor.Index ).Select( x => (x.Which, x.Where) ).Distinct() );
		}
		// Those are for the whole scene too, but from wherever the part that's playing is
		foreach ( var part in result.Sections ) part.Closed = closed;
		// One recording covers the whole scene, so later sections mustn't start their own
		if ( flags.Contains( "FLAG_USE_ONE_AUDIO" ) ) foreach ( var later in result.Sections.Skip( 1 ) ) later.Audio = null;
		foreach ( var s in result.Sections.Where( x => x.Duration <= 0 ) ) result.Notes.Add( $"a section using '{s.ClipDictionary}' has no duration" );
		return result;
	}

	static void Section( CutsceneSection s, string tag, string[] v )
	{
		switch ( tag )
		{
			case "OFFSET": s.Offset = new( F( v, 0 ), F( v, 1 ), F( v, 2 ) ); break;
			// ORIENT looks like the scene's heading but isn't applied to it. Animations are already turned to match the map:
			// the props scenes bring land within centimetres of the furniture they replace, and metres away if turned by this.
			case "DURATION": s.Duration = Math.Max( 0, F( v, 0 ) / 1000f ); break;
			case "AUDIO": s.Audio = v[0].ToLowerInvariant(); break;
			case "ANIM": s.ClipDictionary = v[0].ToLowerInvariant(); break;
			case "CAMERA": s.CameraClip = v[0].ToLowerInvariant(); break;
			case "MODELS" when v.Length >= 3:
				s.Actors.Add( new CutsceneActor { Index = I( v, 0 ), Model = v[1].ToLowerInvariant(), Clip = v[2].ToLowerInvariant(), FaceClip = v.Length > 3 ? v[3].ToLowerInvariant() : null } );
				break;
			case "VEHICLE_DETAILS" when v.Length >= 5:
				if ( Actor( s, v ) is { } car ) car.Paint = [I( v, 1 ), I( v, 2 ), I( v, 3 ), I( v, 4 )];
				break;
			case "LIGHTS": s.Lights.Add( v[0].ToLowerInvariant() ); break;
			case "ATTACHMENT" when v.Length >= 3:
				if ( Actor( s, v ) is { } child ) { child.AttachedTo = I( v, 1 ); child.AttachedBone = (ushort)I( v, 2 ); }
				break;
			case "REMOVE" or "FIXUP" when v.Length >= 4:
				s.Hidden.Add( (new( F( v, 0 ), F( v, 1 ), F( v, 2 ) ), v[3].ToLowerInvariant(), v.Length > 4 ? F( v, 4 ) : 1.5f) );
				break;
		}
	}

	/// <summary>The four corners at the bottom of a box, and how high it is.</summary>
	static (RVec3 Min, RVec3 Max) Box( string[] v )
	{
		float Least( int from ) => Enumerable.Range( 0, 4 ).Min( i => F( v, from + i * 3 ) );
		float Most( int from ) => Enumerable.Range( 0, 4 ).Max( i => F( v, from + i * 3 ) );
		return (new( Least( 0 ), Least( 1 ), Least( 2 ) ), new( Most( 0 ), Most( 1 ), Least( 2 ) + F( v, 12 ) ));
	}

	static CutsceneActor Actor( CutsceneSection s, string[] v ) { var index = I( v, 0 ); return s.Actors.FirstOrDefault( x => x.Index == index ); }
	static float F( string[] v, int i ) => i < v.Length && float.TryParse( v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) && float.IsFinite( f ) ? f : 0;
	static int I( string[] v, int i ) => i < v.Length && int.TryParse( v[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n ) ? n : 0;
}
