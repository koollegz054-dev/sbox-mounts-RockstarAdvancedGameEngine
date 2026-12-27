using System.Buffers.Binary;
using System.Reflection;
using RageMounts.Core;
using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Graphics;
using RageMounts.Rdr1;

/// <summary>Checks for moving about on foot, with a made up character whose animations are worked out here.</summary>
static class MovementChecks
{
	public static readonly (string Name, Action Run)[] All =
	[
		( "Movement animations are found by their exact names", Names ),
		( "Movement animations are measured, and know which foot is forward", Strides ),
		( "Characters walk unless they're told to run", Walking ),
		( "Characters turn, stop on the right foot and don't walk into walls", Turning ),
		( "Jumps leave the ground once and land", Jumping ),
		( "Knees bend to put feet where they're told", Reaching ),
		( "A body gone limp bends where people do", Limp ),
		( "Everyone in RDR1 is offered, and nobody's hat is", People ),
		( "Gun sounds in blocks of any size decode", Blocks )
	];

	/// <summary>Somebody standing with their arms out, by the names either game has for that.</summary>
	static RageSkeleton Body( bool city )
	{
		var made = new List<(string Name, int Parent, RVec3 Place)>();
		// In s&box's axes and inches, as that's easier to write down
		void Add( string first, string second, string parent, float x, float y, float z ) => made.Add( (city ? first : second, parent is null ? -1 : made.FindIndex( b => b.Name == (city ? parent.Split( '|' )[0] : parent.Split( '|' )[1]) ), new( x, y, z )) );
		Add( "Char", "root", null, 0, 0, 38 );
		Add( "Char_Spine1", "spine01", "Char|root", 0, 0, 43 );
		Add( "Char_Spine3", "spine03", "Char_Spine1|spine01", 0, 0, 51 );
		Add( "Char_Neck", "neck", "Char_Spine3|spine03", 0, 0, 60 );
		Add( "Char_Head", "head", "Char_Neck|neck", 0, 0, 63 );
		foreach ( var (a, b, y) in new[] { ("L", "l", 1f), ("R", "r", -1f) } )
		{
			Add( $"Char_{a}_UpperArm", $"arm_{b}", "Char_Spine3|spine03", 0, 8 * y, 58 );
			Add( $"Char_{a}_Forearm", $"elbow_{b}", $"Char_{a}_UpperArm|arm_{b}", 0, 14 * y, 49 );
			Add( $"Char_{a}_Hand", $"wrist_{b}", $"Char_{a}_Forearm|elbow_{b}", 0, 19 * y, 41 );
			Add( $"Char_{a}_Thigh", $"hip_{b}", "Char|root", 0, 4 * y, 37 );
			Add( $"Char_{a}_Calf", $"knee_{b}", $"Char_{a}_Thigh|hip_{b}", 0, 4 * y, 20 );
			Add( $"Char_{a}_Foot", $"ankle_{b}", $"Char_{a}_Calf|knee_{b}", 0, 4 * y, 4 );
		}
		var axes = city ? RageAxes.ZUp : RageAxes.YUp;
		return new RageSkeleton { Bones = [.. made.Select( ( b, i ) => new RageBone { Name = b.Name, Id = (ushort)(i + 1), Parent = b.Parent, Position = axes.FromPosition( b.Parent < 0 ? b.Place : b.Place - made[b.Parent].Place ), Rotation = RQuat.Identity } )] };
	}

	static void Limp()
	{
		foreach ( var city in new[] { true, false } )
		{
			var axes = city ? RageAxes.ZUp : RageAxes.YUp;
			var limbs = Limbs.Of( Body( city ), axes );
			Check.Equal( 14, limbs.Count );
			Check.True( limbs.Sum( x => x.Mass ) is > 60 and < 110 );
			for ( var i = 1; i < limbs.Count; i++ ) Check.True( limbs[i].Parent >= 0 && limbs[i].Parent < i && limbs[i].Least < limbs[i].Most );
			// Bending it by some degrees has to take a shin back and a forearm forward, and never the other way
			foreach ( var (name, forward) in new[] { ("left calf", -1f), ("right calf", -1f), ("left forearm", 1f), ("right forearm", 1f) } )
			{
				var limb = limbs.Find( x => x.Name == name );
				Check.True( limb.Hinge && limb.Most > 90 && limb.Least > -15 );
				var axis = limb.OnParent.Rotation.Rotate( new( 0, 0, 1 ) );
				var way = limb.To - limb.From;
				// The bones aren't turned to begin with, so this is what a small turn around that does to it
				var goes = new RVec3( axis.Y * way.Z - axis.Z * way.Y, axis.Z * way.X - axis.X * way.Z, axis.X * way.Y - axis.Y * way.X );
				Check.True( goes.X * forward > 0.9f * MathF.Sqrt( goes.LengthSquared ), $"{name} goes {goes.X:0.0} {goes.Y:0.0} {goes.Z:0.0}" );
			}
			// They hang together where the bones do
			var elbow = limbs.Find( x => x.Name == "left forearm" );
			Check.Near( 0, elbow.OnSelf.Position.LengthSquared );
			Check.True( Math.Abs( elbow.OnParent.Position.Y - 6 ) < 0.01f && Math.Abs( elbow.OnParent.Position.Z + 9 ) < 0.01f );
		}
		Check.Equal( 0, Limbs.Of( new RageSkeleton { Bones = [new RageBone { Name = "chassis", Id = 1, Parent = -1, Rotation = RQuat.Identity }] }, RageAxes.ZUp ).Count );
	}

	/// <summary>An animation with a value for every frame, put straight into the clip as no test file has one.</summary>
	internal static RageClip Clip( string name, float seconds, params (byte Track, ushort Bone, Func<float, float[]> Values)[] tracks )
	{
		const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
		var frames = (int)MathF.Round( seconds * 30 ) + 1;
		var clip = new RageClip { Name = name, Hash = RageHash.Of( name ), Frames = frames, Duration = seconds };
		var block = new Dictionary<(byte, ushort), RageChannel[]>();
		foreach ( var (track, bone, values) in tracks )
			block[(track, bone)] = [.. Enumerable.Range( 0, values( 0 ).Length ).Select( c =>
			{
				var channel = new RageChannel { Kind = ChannelKind.RawFloat };
				typeof( RageChannel ).GetField( "values", hidden )!.SetValue( channel, Enumerable.Range( 0, frames ).Select( f => values( f / 30f )[c] ).ToArray() );
				return channel;
			} )];
		typeof( RageClip ).GetField( "blocks", hidden )!.SetValue( clip, new[] { block } );
		typeof( RageClip ).GetField( "framesPerBlock", hidden )!.SetValue( clip, frames );
		return clip;
	}

	/// <summary>Someone a metre off the ground at the hips, with GTA IV's names and its Z up and Y ahead.</summary>
	static RageSkeleton Person()
	{
		RageBone Bone( string name, ushort id, int parent, float x, float z ) => new() { Name = name, Id = id, Parent = parent, Position = new( x, 0, z ) };
		return new RageSkeleton
		{
			Bones =
			[
				Bone( "Char", 0, -1, 0, 0 ), Bone( "Char_Pelvis", 1, 0, 0, 0 ),
				Bone( "Char_L_Thigh", 2, 1, -0.1f, 0 ), Bone( "Char_L_Calf", 3, 2, 0, -0.45f ), Bone( "Char_L_Foot", 4, 3, 0, -0.45f ), Bone( "Char_L_Toe0", 5, 4, 0, -0.1f ),
				Bone( "Char_R_Thigh", 6, 1, 0.1f, 0 ), Bone( "Char_R_Calf", 7, 6, 0, -0.45f ), Bone( "Char_R_Foot", 8, 7, 0, -0.45f ), Bone( "Char_R_Toe0", 9, 8, 0, -0.1f )
			]
		};
	}

	static float[] Turn( float x, float z )
	{
		// About X swings a leg, about Z turns somebody round
		var (sx, cx) = MathF.SinCos( x / 2 );
		var (sz, cz) = MathF.SinCos( z / 2 );
		return [sx * cz, 0, sz * cx, cx * cz];
	}

	/// <summary>One that carries them, turns them and swings their legs, so many pairs of steps in all.</summary>
	/// <param name="metres">How far ahead it goes a second.</param>
	/// <param name="from">Which part of a pair of steps it begins with.</param>
	static RageClip Going( string name, float seconds, float metres, float turn = 0, float steps = 0, float from = 0 ) => Clip( name, seconds,
		(TrackId.MoverPosition, 0, t => [0, metres * t, 0]), (TrackId.MoverRotation, 0, t => Turn( 0, turn * MathF.PI / 180 * Math.Min( 1, t / seconds ) )),
		(TrackId.BoneRotation, 2, t => Turn( 0.5f * MathF.Sin( (from + steps * t / seconds) * MathF.Tau ), 0 )), (TrackId.BoneRotation, 6, t => Turn( -0.5f * MathF.Sin( (from + steps * t / seconds) * MathF.Tau ), 0 )) );

	static readonly Dictionary<string, List<RageClip>> Library = new()
	{
		["move_player"] =
		[
			Going( "idle", 1, 0 ), Going( "walk", 1, 1.5f, steps: 1 ), Going( "run", 0.6f, 5, steps: 1, from: 0.25f ), Going( "sprint", 0.5f, 7, steps: 1 ),
			Going( "wstart", 0.5f, 0.7f, steps: 0.5f ), Going( "wstart_turn_l90", 0.5f, 0.5f, 90, 0.5f ), Going( "wstart_turn_r90", 0.5f, 0.5f, -90, 0.5f ), Going( "runstart_fwd", 0.7f, 3, steps: 1 ),
			Going( "wstop_l", 1, 0.2f, steps: 0.1f ), Going( "wstop_r", 1, 0.2f, steps: 0.1f, from: 0.5f ), Going( "rstop_l", 1, 0.5f, steps: 0.1f ), Going( "rstop_r", 1, 0.5f, steps: 0.1f, from: 0.5f ),
			Going( "run_turn_180_l", 1, 1, 180, 1 ), Going( "run_turn_180_r", 1, 1, -180, 1, 0.5f )
		],
		["jump_std"] =
		[
			Going( "jump_on_spot", 2, 0 ), Going( "jump_takeoff_l", 0.4f, 4, steps: 0.5f ), Going( "jump_takeoff_r", 0.4f, 4, steps: 0.5f, from: 0.5f ), Going( "jump_inair_l", 1.6f, 5 ), Going( "jump_inair_r", 1.6f, 5 ),
			Going( "jump_land_l", 0.5f, 5, steps: 0.8f ), Going( "jump_land_r", 0.5f, 5, steps: 0.8f, from: 0.5f ), Going( "jump_land_roll", 2, 1 )
		],
		["climb_std"] = [Going( "fall_fall", 0.8f, 0 ), Going( "fall_land", 1, 0 )],
		["move_crouch"] = [Going( "idle", 2, 0 ), Going( "walk", 1, 1, steps: 1 ), Going( "wstart", 0.3f, 0.5f )]
	};

	static MoveSet Moves() => MoveSet.Build( RageGame.GtaIv, RageAxes.ZUp, Person(), name => Library.GetValueOrDefault( name ) );

	/// <summary>Somebody walking about on level ground, stepped along at sixty frames a second.</summary>
	sealed class Walker( MoveSet moves )
	{
		public readonly Locomotion Motion = new( moves );
		public float X, Y, Z, Falling;
		public int Leaps;
		public bool Grounded = true, Blocked;
		public readonly List<string> Did = [];

		public Walker For( float seconds, float yaw = 0, int pace = 0, bool crouch = false, bool jump = false )
		{
			for ( var t = 0f; t < seconds - 0.001f; t += 1 / 60f )
			{
				Motion.Advance( 1 / 60f, new Wish( yaw, pace, crouch, jump ), new Footing( Grounded, Falling, Blocked ) );
				jump = false;
				if ( Motion.Up > 0 ) { Leaps++; Grounded = false; Falling = -Motion.Up; }
				var (x, y) = Motion.Velocity;
				(X, Y) = (X + x / 60, Y + y / 60);
				if ( !Grounded )
				{
					Falling += 800 / 60f;
					Z -= Falling / 60;
					if ( Z <= 0 ) { (Z, Grounded) = (0, true); Motion.Touch( new Wish( yaw, pace, crouch, false ), Falling ); Falling = 0; }
				}
				if ( Did.LastOrDefault() != Motion.Playing ) Did.Add( Motion.Playing );
				var layers = new List<Layer>();
				Motion.Collect( layers );
				Check.True( layers.Count > 0 );
				if ( MathF.Abs( layers.Sum( x => x.Weight ) - 1 ) > 0.01f ) throw new InvalidOperationException( $"{Motion.Playing} is shown {layers.Sum( x => x.Weight ):0.00} times over" );
			}
			return this;
		}
	}

	static void Names()
	{
		// John once stood about being shot in the stomach, as that was the shortest name with "stn" in it
		List<RageClip> gent = [.. new[] { "gent_nor_stn_shot_react_01_sub", "gent_nor_hnd_stn_whst", "gent_nor_hnd_stn", "gent_nor_hnd_for_wlk_sto_00", "gent_nor_hnd_for_wlk", "gent_nor_hnd_for_run", "gent_nor_hnd_for_spr", "gent_crc_hnd_for_run" }.Select( x => Going( x, 1, 1 ) )];
		var set = MoveSet.Build( RageGame.Rdr1, RageAxes.YUp, new RageSkeleton(), x => x == "gent" ? gent : null );
		Check.Equal( "gent_nor_hnd_stn gent_nor_hnd_for_wlk gent_nor_hnd_for_run gent_nor_hnd_for_spr", string.Join( ' ', set.Gaits.Prepend( set.Idle ).Select( x => x.Clip.Name ) ) );
		Check.Equal( (null, 1), (set.Crouched, set.Stops[0].Length) );
		Check.True( set.Missing.Contains( "nor_hnd_jmp_fal" ) );
		Check.Equal( (true, false, false), (MoveSet.Wanted( RageGame.Rdr1, "gent_nor_hnd_stn" ), MoveSet.Wanted( RageGame.Rdr1, "gent_nor_hnd_spr_lyr01_sub" ), MoveSet.Wanted( RageGame.Rdr1, "gent_hrs_hnd_stn" )) );
		// Everybody can jump, even if only the players have an animation for it
		Check.Equal( "gped gped_idl0 gent", string.Join( ' ', MoveSet.Files( RageGame.Rdr1, null, false, false ).Select( x => x.File ) ) );
		Check.Equal( "fema", MoveSet.Files( RageGame.Rdr1, null, true, false )[0].File );
		Check.Equal( "move_cop move_player", string.Join( ' ', MoveSet.Files( RageGame.GtaIv, "move_cop", false, false ).Take( 2 ).Select( x => x.File ) ) );
		Check.Equal( 0, MoveSet.Build( RageGame.GtaIv, RageAxes.ZUp, new RageSkeleton(), _ => null ).Gaits.Length );
	}

	static void Strides()
	{
		var set = Moves();
		Check.Near( 1.5f * 39.3700787f, set.Gaits[0].Speed );
		Check.Near( 90, set.Starts[0][1].Turn );
		// A half turn comes out as either way round unless it's followed
		Check.Equal( (180f, -180f), (MathF.Round( set.Turns[1][0].Turn ), MathF.Round( set.Turns[1][1].Turn )) );
		// The run begins a quarter of the way through a pair of steps
		Check.True( MathF.Abs( Cycles.Apart( 0.25f, set.Gaits[1].Shift ) ) < 0.03f );
		foreach ( var (stride, enter) in new[] { (set.Stops[0][0], 0f), (set.Stops[0][1], 0.5f), (set.Turns[1][1], 0.5f) } )
			if ( MathF.Abs( Cycles.Apart( enter, stride.Enter ) ) > 0.04f ) throw new InvalidOperationException( $"{stride.Clip.Name} starts {stride.Enter:0.00} of the way through a pair of steps" );
		// Going ahead while turning left ends up to the left, whatever way they were facing when it was recorded
		var (x, y) = set.Starts[0][1].Moved( 0, 0.5f );
		Check.True( x > 5 && MathF.Abs( y ) < 0.01f );
		var (_, across) = set.Starts[0][1].Moved( 0.45f, 0.5f );
		Check.True( across < -0.5f );
	}

	static void Walking()
	{
		var set = Moves();
		var walker = new Walker( set ).For( 1 );
		Check.Equal( (0f, 0f), (walker.X, walker.Y) );
		walker.For( 3, pace: 1 );
		Check.Equal( "idle wstart walk", string.Join( ' ', walker.Did ) );
		Check.Near( 1.5f * 39.3700787f, walker.Motion.Velocity.X );
		walker.For( 2, pace: 2 );
		Check.Near( 5 * 39.3700787f, walker.Motion.Velocity.X );
		walker.For( 2, pace: 3 );
		Check.Near( 7 * 39.3700787f, walker.Motion.Velocity.X );
		walker.For( 3 );
		Check.Equal( (Locomotion.Doing.Standing, "idle", 0f), (walker.Motion.State, walker.Motion.Playing, walker.Motion.Velocity.X) );
		Check.True( MathF.Abs( walker.Y ) < 0.1f );

		walker.Did.Clear();
		walker.For( 1, crouch: true ).For( 2, pace: 3, crouch: true );
		Check.True( walker.Motion.Crouched );
		// There's no crouched run here, so walking is as fast as it gets
		Check.Near( 39.3700787f, walker.Motion.Velocity.X );
		walker.For( 1, pace: 1 );
		Check.Equal( false, walker.Motion.Crouched );
		Check.Near( 1.5f * 39.3700787f, walker.Motion.Velocity.X );
	}

	static void Turning()
	{
		var set = Moves();
		var walker = new Walker( set ).For( 0.5f ).For( 1, yaw: 85, pace: 1 );
		Check.Equal( "idle wstart_turn_l90 walk", string.Join( ' ', walker.Did ) );
		Check.True( MathF.Abs( walker.Motion.Yaw - 85 ) < 2 );
		walker.For( 2, yaw: 0, pace: 2 );
		Check.True( MathF.Abs( walker.Motion.Yaw ) < 1 );
		walker.Did.Clear();
		walker.For( 2, yaw: 178, pace: 2 );
		Check.True( walker.Did.Any( x => x.StartsWith( "run_turn_180" ) ) );
		Check.True( MathF.Abs( Degrees.Wrap( walker.Motion.Yaw - 178 ) ) < 2 );

		// Whenever they stop they finish the step first, so it starts with the foot that's forward
		for ( var i = 0; i < 12; i++ )
		{
			walker = new Walker( set ).For( 0.3f ).For( 2 + i / 12f, pace: 1 );
			while ( walker.Motion.State is Locomotion.Doing.Going ) walker.For( 1 / 60f );
			Check.Equal( Locomotion.Doing.Stopping, walker.Motion.State );
		}

		walker = new Walker( set ).For( 0.5f ).For( 2, pace: 2 );
		walker.Blocked = true;
		walker.For( 1, pace: 2 );
		Check.Equal( (Locomotion.Doing.Standing, 0f), (walker.Motion.State, walker.Motion.Velocity.X) );
		walker.Did.Clear();
		walker.For( 1, pace: 2 );
		Check.Equal( "idle", string.Join( ' ', walker.Did ) );
	}

	static void Jumping()
	{
		var set = Moves();
		var walker = new Walker( set ).For( 0.5f ).For( 3, jump: true );
		Check.Equal( (1, "idle jump_on_spot idle", 0f), (walker.Leaps, string.Join( ' ', walker.Did ), walker.X) );
		walker.For( 2, pace: 2 );
		walker.Did.Clear();
		walker.For( 2, pace: 2, jump: true );
		Check.Equal( 2, walker.Leaps );
		foreach ( var part in new[] { "jump_takeoff", "jump_inair", "jump_land", "run" } ) Check.True( walker.Did.Any( x => x.StartsWith( part ) ) );

		// Off a ledge they fall without having jumped, and a long way down hurts
		walker = new Walker( set ).For( 0.5f ).For( 2, pace: 2 );
		(walker.Grounded, walker.Z) = (false, 400);
		walker.Did.Clear();
		walker.For( 4, pace: 2 );
		Check.Equal( (0, true, true), (walker.Leaps, walker.Did.Contains( "fall_fall" ), walker.Did.Contains( "jump_land_roll" )) );
	}

	static void Reaching()
	{
		var person = Person();
		var legs = new Legs( person, RageAxes.ZUp );
		Check.Equal( 2, legs.Both.Length );
		var pose = person.BindPose();
		// A knee that's already a little bent, as one that's dead straight could go either way
		var left = legs.Both[0];
		legs.Turn( pose, left.Hip, new RQuat( 0.1f, 0, 0, 1 ).Normalized() );
		legs.Turn( pose, left.Knee, new RQuat( -0.2f, 0, 0, 1 ).Normalized() );
		var foot = pose[left.Ankle].Rotation;
		var target = pose[left.Ankle].Position + new RVec3( 0, 0, 0.2f );
		legs.Reach( pose, left, target );
		Check.True( (pose[left.Ankle].Position - target).LengthSquared < 1e-6f );
		Check.Near( 0.45f, MathF.Sqrt( (pose[left.Hip].Position - pose[left.Knee].Position).LengthSquared ) );
		Check.Near( 0.45f, MathF.Sqrt( (pose[left.Knee].Position - pose[left.Ankle].Position).LengthSquared ) );
		Check.Near( 0.1f, MathF.Sqrt( (pose[left.Ankle].Position - pose[left.Toe].Position).LengthSquared ) );
		Check.Near( foot.X, pose[left.Ankle].Rotation.X );
		// The knee went forward and not backwards
		Check.True( pose[left.Knee].Position.Y > pose[left.Hip].Position.Y );
		// Too far is as far as it goes
		legs.Reach( pose, left, target - new RVec3( 0, 0, 9 ) );
		Check.True( pose.All( x => x.Position.IsFinite ) );
		Check.Equal( 0, new Legs( new RageSkeleton(), RageAxes.YUp ).Both.Length );
	}

	static void People()
	{
		foreach ( var name in new[] { "player_default", "com_wife", "anc_nemesis", "gan_dutchs_h_03_cs", "amb_fc_townfolk02", "arm_hispanic_e_11_cs", "horsemangy02" } ) Check.True( Rdr1Names.IsCharacter( name ) );
		foreach ( var name in new[] { "player_default_set_player_default_hat", "gan_dutchs_h_03_cs_gan_dutchs_h_03_hat_cs", "arm_blacksmith01x_p_cus_blacksmithdoor01x", "p_gen_deadpokerplayer01x", "wagon01x", "" } ) Check.Equal( (name, false), (name, Rdr1Names.IsCharacter( name )) );
	}

	static void Blocks()
	{
		var random = new Random( 3 );
		foreach ( var size in new[] { 256, 512, 1024, 140 } )
		{
			var data = new byte[size * 9 + size / 3];
			random.NextBytes( data );
			for ( var at = 0; at < data.Length; at += size ) { data[at] = (byte)random.Next( 7 ); BinaryPrimitives.WriteInt16LittleEndian( data.AsSpan( at + 1 ), 40 ); }
			var whole = Adpcm.Microsoft( data, size );
			Check.Equal( true, Adpcm.Blocks( data, whole.Length - 5 ).AsSpan().SequenceEqual( whole.AsSpan( 0, whole.Length - 5 ) ) );

			for ( var at = 0; at < data.Length; at += size ) (data[at], data[at + 2], data[at + 3]) = (200, (byte)random.Next( 89 ), 0);
			var samples = 9 * ((size - 4) * 2 + 1) + (size / 3 - 4) * 2 + 1;
			Check.Equal( samples, Adpcm.Blocks( data, samples ).Length );
		}
		Check.Throws<RageFormatException>( () => Adpcm.Blocks( new byte[] { 99, 99, 99, 99, 99, 99, 99, 99 }, 4000 ) );
		Check.Throws<RageFormatException>( () => Adpcm.Blocks( [], 10 ) );
	}
}
