using RageMounts.Core.Animation;
using RageMounts.Core.Audio;
using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

public sealed partial class RagePerson
{
	/// <summary>What they do about whoever they're after, or null for somebody with nothing against anyone.</summary>
	internal Fighter Fight { get; private set; }

	/// <summary>How much of the harm that anybody but the player does them they take, for somebody a mission can't do without.</summary>
	internal float Spared { get; set; } = 1;

	/// <summary>Where the middle of them is, for somebody aiming at it.</summary>
	internal Vector3 Middle => limp is not null ? limp.Hips : WorldPosition + Vector3.Up * (Chair is not null ? 30 : down > 0 ? 10 : 46);
	/// <summary>What they sit in or on, or null.</summary>
	internal GameObject Seat => Chair.IsValid() ? (Chair.GetComponentInParent<RageVehicle>() as RageBody ?? Chair.GetComponentInParent<RageAnimal>())?.GameObject : null;
	/// <summary>How fast they're walking, and which way.</summary>
	internal Vector3 Moving => body.IsValid() && body.Enabled ? body.Velocity : 0;
	internal float Quick => Moving.WithZ( 0 ).Length;

	/// <summary>Has them walk the way somebody does with what's in their hands.</summary>
	internal void Walk( MoveSet with ) { if ( actor.IsValid() && actor.Ready ) actor.Motion.Change( with ); }

	/// <summary>Has them go after somebody.</summary>
	/// <param name="weapon">What with. Null is their fists.</param>
	internal Fighter Hate( GameObject foe, WeaponSpec weapon = null, RageGameMount from = null )
	{
		if ( Fight is null )
		{
			Fight = new Fighter( this );
			(fled, Goal) = (0, null);
			if ( actor.IsValid() ) actor.Arms = Fight.Arms;
			_ = Fight.Arms.Take( from ?? Source, weapon );
		}
		Fight.Foe = foe;
		// They've just been given a reason to know where that is
		if ( foe.IsValid() ) Fight.Tell( foe.WorldPosition );
		return Fight;
	}

	/// <summary>Has them go back to what they were doing.</summary>
	internal void Forgive()
	{
		if ( Fight is null ) return;
		Fight.Arms.Stow();
		Fight = null;
		if ( actor.IsValid() ) actor.Arms = null;
		if ( moves is not null ) Walk( moves );
		(waits, home) = (2, WorldPosition);
	}

	internal bool FiredAtPlayer;
	Temper? temper;
	bool? carries;
	bool Carries => carries ??= RageSystem.CivilianOdds > 0 && Game.Random.Int( 1, Math.Clamp( RageSystem.CivilianOdds, 1, 10000 ) ) == 1;
	internal Temper Temper => temper ??= Tempers.Of( Source, Named );

	/// <summary>What they do about somebody who's hurt or threatened them: some don't stand for it.</summary>
	/// <returns>Whether they'll fight rather than run.</returns>
	bool Resist( GameObject by, bool hurt )
	{
		if ( Fight is not null )
		{
			if ( hurt && !GameObject.Tags.Has( "ragemission" ) && by.IsValid() && by != GameObject && Foe.Alive( by ) )
			{
				Fight.Foe = by;
				Fight.Tell( by.WorldPosition );
			}
			return true;
		}
		if ( dead || Chair is not null || !Ready || !by.IsValid() || by == GameObject || !Foe.Alive( by ) ) return false;
		var kind = Temper;
		var civilian = !GameObject.Tags.Has( "ragemission" ) && (kind is Temper.Meek or Temper.Brave or Temper.Armed);
		if ( !civilian && (kind == Temper.Meek || kind == Temper.Brave && !hurt) ) return false;
		if ( civilian && !Carries && (kind == Temper.Meek || !hurt) ) return false;
		Say( kind == Temper.Law ? Topic.Arrest : Topic.Angry, true );
		var weapon = civilian ? Carries ? Source.Weapons.Values.FirstOrDefault( x => x.Kind == WeaponKind.Pistol && x.Gun ) : null : kind == Temper.Brave ? null : Tempers.Weapon( Source, Named );
		var fight = Hate( by, weapon );
		(fight.Tires, fight.Skill) = (kind == Temper.Brave ? 7 : 18, kind == Temper.Law ? 0.45f : 0.3f);
		return true;
	}

	/// <summary>Calls on whoever's on the same side to help.</summary>
	void Rally( GameObject by )
	{
		if ( Temper is not (Temper.Gang or Temper.Law) ) return;
		foreach ( var other in Scene.GetAllComponents<RagePerson>() )
			if ( other != this && other.Temper == Temper && !other.Dead && Tempers.Side( other.Named ) == Tempers.Side( Named ) && other.WorldPosition.Distance( WorldPosition ) < 1100 ) other.Resist( by, true );
	}
}
