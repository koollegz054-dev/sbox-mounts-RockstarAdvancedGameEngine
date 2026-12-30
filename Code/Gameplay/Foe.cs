namespace RageMounts.Gameplay;

/// <summary>
/// Somebody that others are after, who's either the player or one of the games' own people. Whichever it is, this knows where
/// they stand, what they sit in, and whether they're still alive.
/// </summary>
internal static class Foe
{
	/// <summary>The player at this PC, or null.</summary>
	public static PlayerController Player( Scene scene ) => scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );

	public static bool IsPlayer( GameObject who ) => who.IsValid() && who.GetComponent<PlayerController>() is { IsProxy: false };

	public static bool Alive( GameObject who ) => who.IsValid() && who.Active && who.GetComponent<RagePerson>() is not { Dead: true };

	/// <summary>What they drive or ride, or null.</summary>
	public static RageBody Seat( GameObject who )
	{
		var chair = who.GetComponent<RagePerson>() is { } person ? person.Chair : who.GetComponentInParent<BaseChair>();
		return chair.IsValid() ? chair.GetComponentInParent<RageVehicle>() is { } car ? car : chair.GetComponentInParent<RageAnimal>() : null;
	}

	public static Vector3 Chest( GameObject who )
	{
		if ( who.GetComponent<RagePerson>() is { } person ) return person.Middle;
		var place = who.WorldPosition;
		if ( Seat( who ) is not null ) return place + Vector3.Up * 26;
		return place + Vector3.Up * (RageController.Current is { } lead && lead.IsValid() && lead.GameObject == who && lead.Crouched ? 30 : 46);
	}

	public static Vector3 Velocity( GameObject who ) => Seat( who ) switch
	{
		RageVehicle { Body: { } body } when body.IsValid() => body.Velocity,
		RageAnimal animal => animal.WorldRotation.Forward * animal.Speed,
		_ => who.GetComponent<PlayerController>() is { } player ? RageController.Current is { } lead && lead.IsValid() && lead.GameObject == who ? lead.Moving : player.Velocity : who.GetComponent<RagePerson>() is { } person ? person.Moving : 0
	};

	/// <summary>Hurts whoever it is, without a bullet having to find them.</summary>
	public static void Hurt( GameObject who, float damage, Vector3 at, GameObject by )
	{
		if ( who.GetComponentInParent<Component.IDamageable>() is not { } alive ) return;
		alive.OnDamage( new DamageInfo( damage, by, by ) { Position = at, Origin = by.IsValid() ? by.WorldPosition : at, Tags = new TagSet { "bullet" } } );
	}
}
