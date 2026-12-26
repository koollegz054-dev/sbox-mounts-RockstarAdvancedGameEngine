using RageMounts.Core.Weapons;
using RageMounts.Mounting;

namespace RageMounts.Gameplay;

/// <summary>Builds a prefab around one model, with the title and preview the Q menu shows.</summary>
internal abstract class AssetPrefabLoader( ModelAsset asset ) : ResourceLoader<RageGameMount>
{
	protected ModelAsset Asset => asset;
	/// <param name="model">Null for what loads it itself once it's spawned.</param>
	protected abstract void Build( GameObject root, Model model );
	/// <summary>Whether it goes by a small copy of its model until it's out in the world. Menus list hundreds of them.</summary>
	protected virtual bool Light => false;

	protected override object Load()
	{
		var path = Light ? $"mount://{Host.Ident}/models/previews/{asset.Name}.vmdl" : RageGameMount.ModelPath( Host, asset.Name );
		var model = Light ? null : Model.Load( path );
		if ( !Light && model is not { IsError: false } ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Nice( asset.Name ) ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			// Nothing should run while the prefab is only being described
			Game.ActiveScene.Enabled = false;
			Build( new GameObject( true, asset.Name ), model );
		}
		return builder.Create();
	}

	protected static string Nice( string name ) => string.Join( ' ', name.Split( '_', StringSplitOptions.RemoveEmptyEntries ).Where( x => x is not ("w" or "ig" or "cs") ).Select( x => char.ToUpperInvariant( x[0] ) + x[1..] ) );
}

/// <summary>The held or first-person look of a weapon.</summary>
internal sealed class WeaponModelPrefabLoader( ModelAsset asset, bool firstPerson ) : AssetPrefabLoader( asset )
{
	protected override void Build( GameObject root, Model model )
	{
		var mesh = new GameObject( root, true, "Mesh" );
		mesh.LocalRotation = AlongBarrel( model.Bounds );
		// No first-person arms are mounted, so the weapon alone sits low and right of the view
		if ( firstPerson ) mesh.LocalPosition = new Vector3( 22, -8, -9 );
		var renderer = mesh.AddComponent<ModelRenderer>();
		renderer.Model = model;
		if ( !firstPerson ) return;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
	}

	/// <summary>
	/// Turns a gun to point forwards. Its origin is in the grip, so the barrel is whichever way it reaches furthest.
	/// </summary>
	static Rotation AlongBarrel( BBox bounds )
	{
		var (min, max) = (bounds.Mins, bounds.Maxs);
		var sideways = max.y - min.y > max.x - min.x;
		var backwards = sideways ? max.y < -min.y : max.x < -min.x;
		return Rotation.FromYaw( (sideways ? -90 : 0) + (backwards ? 180 : 0) );
	}
}

internal sealed class WeaponPrefabLoader( ModelAsset asset ) : AssetPrefabLoader( asset )
{
	const float InchesPerMetre = Core.RageAxes.InchesPerMetre;

	protected override void Build( GameObject root, Model model )
	{
		var dropped = root.AddComponent<ModelRenderer>();
		dropped.Model = model;
		root.AddComponent<ModelCollider>().Model = model;
		root.AddComponent<Rigidbody>();

		var weapon = root.AddComponent<RageWeapon>();
		(weapon.Dropped, weapon.Mount, weapon.Named) = (dropped, Host.Ident, Asset.Name);
		weapon.DisplayName = Host.Weapons.GetValueOrDefault( Asset.Name )?.Title ?? Nice( Asset.Name );
		weapon.WorldModelPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/entities/weapons/world/{Asset.Name}.prefab" );
		weapon.ViewModelPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/entities/weapons/view/{Asset.Name}.prefab" );
		if ( Host.Weapons.GetValueOrDefault( Asset.Name ) is not { } stats ) return;

		weapon.UsesAmmo = !stats.Melee;
		weapon.ClipMaxSize = Math.Max( 1, stats.Clip );
		weapon.StartingAmmo = weapon.ClipMaxSize;
		weapon.PrimaryDelay = Math.Clamp( stats.Interval, 0.03f, 5f );
		weapon.PrimaryAutomatic = stats.Automatic;
		weapon.ReloadTime = stats.Thrown ? 0.5f : stats.Clip == 1 && !stats.LoadsItself ? 1.6f : 2;
		weapon.HoldType = stats.Kind switch
		{
			WeaponKind.Shotgun => WeaponHolds.Shotgun, WeaponKind.Launcher => WeaponHolds.Shoulder, WeaponKind.Smg => WeaponHolds.Smg, WeaponKind.Rifle or WeaponKind.Sniper => WeaponHolds.Rifle, WeaponKind.Pistol => WeaponHolds.Pistol,
			WeaponKind.Knife or WeaponKind.Club => WeaponHolds.Melee, _ => WeaponHolds.Throwable
		};
		weapon.Ballistics = weapon.Ballistics with
		{
			Damage = stats.Damage, Range = stats.Range * InchesPerMetre, Pellets = stats.Pellets, Force = stats.Force * 60, Radius = 0.4f,
			SpreadBase = new Vector2( stats.Spread, stats.Spread ), SpreadGrowth = stats.Automatic ? new Vector2( 1.2f, 1.2f ) : 0
		};
	}
}

internal sealed class VehiclePrefabLoader( ModelAsset asset ) : AssetPrefabLoader( asset )
{
	protected override bool Light => true;
	protected override void Build( GameObject root, Model model )
	{
		var vehicle = root.AddComponent<RageVehicle>();
		(vehicle.Mount, vehicle.Named) = (Host.Ident, Asset.Name);
	}
}

internal sealed class CharacterPrefabLoader( ModelAsset asset ) : AssetPrefabLoader( asset )
{
	protected override bool Light => true;
	protected override void Build( GameObject root, Model model ) => Add( root, Host, Asset.Name );

	/// <summary>People and animals are different things to s&amp;box, though not to the games.</summary>
	internal static RageBody Add( GameObject root, RageGameMount host, string name )
	{
		RageBody made = host.Game == Core.Graphics.RageGame.Rdr1 && Core.Animation.AnimalMoves.Is( name ) ? root.AddComponent<RageAnimal>() : root.AddComponent<RagePerson>();
		(made.Mount, made.Named) = (host.Ident, name);
		return made;
	}
}

/// <summary>Spawning this from the stock Q menu plays the cutscene. It cleans up after itself.</summary>
internal sealed class CutscenePrefabLoader( string name ) : ResourceLoader<RageGameMount>
{
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", $"Cutscene: {name}" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var trigger = new GameObject( true, name ).AddComponent<RageCutsceneTrigger>();
			trigger.Cutscene = $"{Host.Ident}/{name}";
		}
		return builder.Create();
	}
}
