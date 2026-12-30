using System.Buffers.Binary;
using System.Text;
using RageMounts.Core.Graphics;

namespace RageMounts.Core.Audio;

/// <summary>What somebody could have a reason to say.</summary>
internal enum Topic { Greet, Goodbye, Bumped, Surprised, Frightened, Threatened, Robbed, Blocked, Crashed, Dodging, Talking, Angry, Arrest, Chase, Fight, Lost, Help, Pain, Agony, Death }

/// <summary>One line, and which of the game's sound files it's in.</summary>
internal readonly record struct SpokenLine( string Bank, uint Wave );

/// <summary>
/// A game's list of everybody's lines. Each voice has some for each of a few dozen situations, and both games keep them the
/// same way: which file they're in, the name of the situation and how many there are, with the recordings themselves named
/// after the situation and numbered from one.
/// </summary>
internal sealed class SpeechIndex
{
	const int LineSize = 14, VoiceSize = 10;
	readonly byte[] data;
	readonly int lines;
	readonly Dictionary<uint, (int First, int Count)> voices = [];
	readonly List<string> banks = [];

	public SpeechIndex( byte[] file )
	{
		data = file;
		var at = 0;
		int Number()
		{
			if ( at + 4 > data.Length ) throw new RageFormatException( "the list of voices is cut short" );
			at += 4;
			return BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at - 4 ) );
		}
		int Count( int size )
		{
			var count = Number();
			return count >= 0 && at + (long)count * size <= data.Length ? count : throw new RageFormatException( "not a list of voices" );
		}
		var skipped = Count( 1 );
		at += skipped;
		var all = Count( LineSize );
		lines = at;
		at += all * LineSize;
		for ( var left = Count( VoiceSize ); left > 0; left--, at += VoiceSize )
		{
			var first = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) ) / LineSize;
			int count = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at + 8 ) );
			if ( first >= 0 && first + count <= all ) voices[BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at + 4 ) )] = (first, count);
		}
		var names = Count( 4 );
		var table = at;
		at += names * 4;
		for ( var i = 0; i < names; i++ )
		{
			var start = at + BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( table + i * 4 ) );
			var end = start < 0 || start >= data.Length ? -1 : Array.IndexOf( data, (byte)0, start );
			banks.Add( end < 0 ? "" : Encoding.Latin1.GetString( data, start, end - start ) );
		}
	}

	public int Count => voices.Count;
	public IReadOnlyList<string> Banks => banks;
	public bool Has( uint voice ) => voices.ContainsKey( voice );

	/// <summary>Everything a voice has to say in a situation.</summary>
	public List<SpokenLine> Lines( uint voice, string situation )
	{
		var result = new List<SpokenLine>();
		if ( !voices.TryGetValue( voice, out var part ) ) return result;
		var wanted = RageHash.Of( situation );
		for ( var i = 0; i < part.Count; i++ )
		{
			var line = data.AsSpan( lines + (part.First + i) * LineSize, LineSize );
			var bank = BinaryPrimitives.ReadInt32LittleEndian( line );
			if ( BinaryPrimitives.ReadUInt32LittleEndian( line[8..] ) != wanted || bank < 0 || bank >= banks.Count ) continue;
			for ( var n = 1; n <= line[13]; n++ ) result.Add( new( banks[bank], RageHash.Of( $"{situation}_{n:00}" ) ) );
		}
		return result;
	}

	/// <summary>Everything a voice has to say when something happens, the best of it first.</summary>
	public List<SpokenLine> Lines( uint voice, Topic topic, RageGame game )
	{
		foreach ( var situation in Situations( topic, game ) ) if ( Lines( voice, situation ) is { Count: > 0 } found ) return found;
		return [];
	}

	/// <summary>What each game calls it, best first.</summary>
	static string[] Situations( Topic topic, RageGame game ) => game == RageGame.GtaIv ? topic switch
	{
		Topic.Greet => ["GENERIC_HI"],
		Topic.Goodbye => ["GENERIC_BYE"],
		Topic.Bumped => ["BUMP", "GANG_BUMP"],
		Topic.Surprised => ["SURPRISED", "SHIT", "SHOCKED"],
		Topic.Frightened => ["GUN_RUN", "SHOCKED", "FIGHT_RUN"],
		Topic.Threatened => ["INTIMIDATE_RESP", "GUN_RUN"],
		Topic.Robbed => ["JACKED_IN_CAR", "JACKED_ON_STREET", "JACKED_SOFT"],
		Topic.Blocked => ["BLOCKED_VEHICLE", "BLOCKED_PED", "BLOCKED_GENERIC"],
		Topic.Crashed => ["CRASH_CAR", "CRASH_GENERIC", "VEHICLE_ATTACKED"],
		Topic.Dodging => ["DODGE", "SURPRISED"],
		Topic.Talking => ["MOBILE_CHAT", "CONV_SMOKE_STATE", "TWO_WAY_PHONE_CHAT"],
		Topic.Angry => ["GENERIC_FUCK_OFF", "FIGHT"],
		Topic.Arrest => ["ARREST_PLAYER", "ARREST_PED", "SPOT_WEAPON", "DRAW_GUN"],
		Topic.Chase => ["CHASE_SOLO", "CHASE_IN_GROUP", "GANG_CHASE"],
		Topic.Fight => ["DRAW_GUN", "FIGHT", "GANG_ATTACK_WARNING", "COVER_ME", "SHOOT"],
		Topic.Lost => ["LOST_HIM", "SCARE_HIDING_SUSPECT", "SUSPECT_IS_ON_FOOT"],
		Topic.Help => ["SHOCKED", "GUN_RUN"],
		_ => Cries( topic )
	} : topic switch
	{
		Topic.Greet => ["GREET"],
		Topic.Goodbye => ["GENERIC_GOODBYE"],
		Topic.Bumped => ["BUMP"],
		Topic.Surprised => ["MINOR_SHOCK"],
		Topic.Frightened => ["MAJOR_SHOCK", "PANIC", "GUN_FIGHT_RUN"],
		Topic.Threatened => ["GUN_POINTED_AT", "PLEAD"],
		Topic.Robbed => ["POST_WAGON_THEFT", "POST_HORSE_THEFT", "VICTIMIZED"],
		Topic.Blocked => ["WHOA", "MINOR_SHOCK"],
		Topic.Crashed => ["MINOR_SHOCK", "WHOA"],
		Topic.Dodging => ["MINOR_SHOCK"],
		Topic.Talking => ["GOSSIP_CAMPFIRE_1", "GOSSIP_REPLY_GENERIC", "PHONE", "GREET"],
		Topic.Angry => ["FIGHT", "VICTIMIZED", "WARN"],
		Topic.Arrest => ["LAW_SUBMIT", "ARREST", "WARN"],
		Topic.Chase => ["LAW_LETHAL", "TAUNT_FIGHT"],
		Topic.Fight => ["TAUNT_FIGHT_SINGLE_ENEMY", "TAUNT_FIGHT", "FIGHT", "LAW_LETHAL"],
		Topic.Lost => ["ESCAPED_LOST_TRACK", "SEARCH_PROBABLY_NOTHING"],
		Topic.Help => ["ATTACK_HELP", "PANIC", "MAJOR_SHOCK"],
		_ => Cries( topic )
	};

	static string[] Cries( Topic topic ) => topic switch { Topic.Pain => ["PAIN_LOW", "PAIN_HIGH"], Topic.Agony => ["PAIN_HIGH", "PAIN_LOW"], _ => ["DEATH_HIGH", "DEATH_LOW"] };

	// ---- Who has which

	/// <summary>
	/// Whose voice one of GTA IV's people has. Its list of things says for most of them, and some of the rest have one of
	/// their own by the same name.
	/// </summary>
	public uint[] VoicesOf( string model, IReadOnlyList<SoundTable> things )
	{
		var result = new List<uint>();
		foreach ( var table in things )
		{
			var record = table.Record( RageHash.Of( model ) );
			for ( var i = 12; i + 4 <= record.Length; i++ )
			{
				var name = BinaryPrimitives.ReadUInt32LittleEndian( record[i..] );
				if ( !voices.ContainsKey( name ) ) continue;
				result.Add( name );
				i += 7;
			}
			if ( result.Count > 0 ) return [.. result];
		}
		foreach ( var name in new[] { model, model.StartsWith( "ig_", StringComparison.OrdinalIgnoreCase ) || model.StartsWith( "cs_", StringComparison.OrdinalIgnoreCase ) ? model[3..] : null } )
			if ( name is not null && voices.ContainsKey( RageHash.Of( name ) ) ) return [RageHash.Of( name )];
		return [];
	}

	/// <summary>
	/// The voice closest to who somebody is, going by what they're called. Both sides of that say much the same in Red Dead
	/// Redemption: "amb_mc_laborer07" and "CAUCASIAN_MALE_LABORER07".
	/// </summary>
	public string Closest( string model, bool woman )
	{
		var name = model.ToLowerInvariant();
		var (wants, trade) = Describe( name, woman );
		var (best, most) = ((string)null, 0);
		foreach ( var bank in banks )
		{
			if ( !bank.Contains( "_PEDS\\", StringComparison.OrdinalIgnoreCase ) ) continue;
			var voice = bank[(bank.LastIndexOf( '\\' ) + 1)..].ToLowerInvariant();
			if ( !voices.ContainsKey( RageHash.Of( voice ) ) ) continue;
			var female = voice.Contains( "female" );
			if ( female != woman ) continue;
			var points = 1;
			var outlaw = voice.StartsWith( "gang" ) || voice.Contains( "criminal" ) || voice.StartsWith( "law" ) || voice.Contains( "army" );
			// Theirs don't say that they're men, as all of them are
			foreach ( var word in wants ) if ( voice.Contains( word ) || outlaw && (word == "_male_" || word == "hispanic" && voice.Contains( "mexican" )) ) points += 8;
			if ( trade.Length > 2 && voice.Contains( trade ) ) points += 6;
			if ( voice.Contains( "_old_" ) != name.Contains( "old" ) ) points -= 3;
			// Those who are up to no good don't sound like those who aren't
			if ( outlaw != (name.StartsWith( "crm" ) || name.StartsWith( "gang" ) || name.StartsWith( "law" ) || name.StartsWith( "arm" ) || name.Contains( "rebel" ) || name.Contains( "marshal" ) || name.Contains( "outlaw" )) ) points -= 5;
			if ( voice.EndsWith( "_dlc" ) ) points -= 4;
			points *= 16;
			// The same number is the same person, and otherwise anybody will do as long as they always have the same one
			points += Digits( voice ) is { Length: > 0 } number && number == Digits( name ) ? 15 : (int)(RageHash.Of( voice + name ) % 13);
			if ( points > most ) (best, most) = (voice, points);
		}
		return best;

		static string Digits( string text )
		{
			var end = text.Length;
			while ( end > 0 && !char.IsAsciiDigit( text[end - 1] ) ) end--;
			var start = end;
			while ( start > 0 && char.IsAsciiDigit( text[start - 1] ) ) start--;
			return text[start..end];
		}
	}

	static (List<string> Words, string Trade) Describe( string name, bool woman )
	{
		var words = new List<string>();
		var parts = name.Split( '_' );
		var race = parts.Length > 1 && parts[0] == "amb" && parts[1].Length == 2 ? parts[1][1] switch { 'a' => "asian", 'b' => "black", 'h' => "hispanic", 'i' or 'n' => "native", _ => "caucasian" }
			: name.Contains( "hispanic" ) || name.Contains( "mex" ) || name.Contains( "rebel" ) || name.Contains( "bandit" ) ? "hispanic" : name.Contains( "black" ) && !name.Contains( "blackwater" ) ? "black" : name.Contains( "asian" ) && !name.Contains( "caucasian" ) ? "asian" : "caucasian";
		words.Add( race == "caucasian" ? "caucasian" : race );
		if ( !woman ) words.Add( "_male_" );
		var trade = new string( (parts.Length > 2 ? parts[2] : parts[^1]).Where( char.IsAsciiLetter ).ToArray() ).Replace( "old", "" );
		foreach ( var (from, to) in new[] { ("shopkeeper", "shopkeeper"), ("sheriff", "sheriff"), ("marshal", "marshal"), ("posse", "posse"), ("official", "official"), ("police", "police"), ("nun", "nun"), ("passenger", "traveler"), ("pedestrian", "townfolk"), ("crowd", "townfolk"), ("ranch", "ranch"), ("factory", "factoryworker") } ) if ( name.Contains( from ) ) trade = to;
		if ( name.StartsWith( "crm" ) ) trade = "criminal";
		return (words, trade);
	}
}
