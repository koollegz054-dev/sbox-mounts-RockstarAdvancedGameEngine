// HEADER: Description = "RAGE model material";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"
Feature( F_ALPHA_TEST, 0..1, "Translucent" );
Feature( F_TRANSLUCENT, 0..1, "Translucent" );
FeatureRule( Allow1( F_ALPHA_TEST, F_TRANSLUCENT ), "Cutout and blended are different kinds of transparency" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
	// Where this was on the model before its bones moved it
	float3 vModelled : TEXCOORD8;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

// For a plant: how far off it's gone, in inches, and how much sooner than that some of them are
float g_flReach < Default( 0.0 ); >;
float g_flThinning < Default( 0.0 ); >;

// Plants shrink into the ground with distance, so there's never a line where they start. WorldPlants does the same sum.
float Grown( VertexInput v )
{
	// Shadows are drawn from the sun, which is far away from everything
	if ( g_flReach <= 0.0 || dot( abs( g_matWorldToProjection[3].xyz ), 1.0 ) < 0.0001 ) return 1.0;
	float3 stands = mul( GetTransformMatrix( v.nInstanceTransformID ), float4( 0.0, 0.0, 0.0, 1.0 ) ).xyz;
	float share = frac( 52.9829189 * frac( dot( floor( stands.xy * 0.25 ), float2( 0.06711056, 0.00583715 ) ) ) );
	float reach = g_flReach * ( 1.0 - g_flThinning * share );
	return smoothstep( 1.0, 0.75, distance( stands, g_vCameraPositionWs ) / reach );
}

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	v.vPositionOs.xyz *= Grown( v );
	PixelInput i = ProcessVertex( v );
	i.vColor = v.vColor;
	i.vModelled = v.vPositionOs;
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );

CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Material", Default3( 1, 1, 1 ) );
CreateInputTexture2D( TextureTranslucency, Linear, 8, "", "_trans", "Material", Default( 1 ) );
CreateInputTexture2D( TextureNormal, Linear, 8, "NormalizeNormals", "_normal", "Material", Default3( 0.5, 0.5, 1 ) );
CreateInputTexture2D( TextureSpecular, Linear, 8, "", "_spec", "Material", Default( 0 ) );
Texture2D g_tColor < Channel( RGB, AlphaWeighted( TextureColor, TextureTranslucency ), Srgb ); Channel( A, Box( TextureTranslucency ), Linear ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tNormal < Channel( RGB, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tSpecular < Channel( R, Box( TextureSpecular ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
CreateInputTexture2D( TextureSnowMap, Linear, 8, "", "_snow", "Material", Default3( 0, 0, 0 ) );
CreateInputTexture2D( TextureSnowBump, Linear, 8, "NormalizeNormals", "_snowbump", "Material", Default3( 0.5, 0.5, 1 ) );
Texture2D g_tSnowMap < Channel( RGB, Box( TextureSnowMap ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tSnowBump < Channel( RGB, Box( TextureSnowBump ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

#define MATERIAL_ALPHA_TEXTURE g_tColor
#include "sbox/pixel.slangh"

// How strongly lamps and screens light themselves up
float g_flGlow < Default( 0 ); >;

// One for what only glows once it's dark
float g_flAtNight < Default( 0 ); >;
// How much of that there is to see at this hour, and of what always glows
float4 g_vLamps < Attribute( "RageLamps" ); Default4( 1.0, 1.0, 0.0, 0.0 ); >;
// One if the fourth number at its corners is how much light from all around gets there, and not how solid it is
float g_flShaded < Default( 0 ); >;

// One for plants that each have a colour of their own to go with the ground
float g_flTinted < Default( 0 ); >;

// How many times more solid something see-through is than its texture says
float g_flSolid < Default( 1.0 ); >;

// What the texture about how it shines means. Nothing if that's only how much. Otherwise its green is how rough it is and its
// alpha how much light from all around gets there, and with two its red says where it's a metal.
float g_flSurface < Default( 0 ); >;

// One for hair. It's thousands of strands that each hide the others from most of the sky, so it mustn't shine like one smooth thing
float g_flHair < Default( 0 ); >;

// The colour a car's body is painted, and at the end which of its colours that is, from one, or nothing if it isn't painted
float4 g_vPaint < Default4( 1.0, 1.0, 1.0, 0.0 ); >;
// What this one car is painted instead, by those numbers, with one at the end if it is
float4 g_vPaint1 < Attribute( "RagePaint1" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vPaint2 < Attribute( "RagePaint2" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vPaint3 < Attribute( "RagePaint3" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vPaint4 < Attribute( "RagePaint4" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
// One for a car that has burnt out
float g_flBurnt < Attribute( "RageBurnt" ); Default( 0.0 ); >;
// One for rivers and ponds, which get ripples and a shine
float g_flWater < Default( 0 ); >;

// Where someone is bleeding, and how far it has soaked in. Each person has their own.
float4 g_vWound1 < Attribute( "RageWound1" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vWound2 < Attribute( "RageWound2" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vWound3 < Attribute( "RageWound3" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vWound4 < Attribute( "RageWound4" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vWound5 < Attribute( "RageWound5" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vWound6 < Attribute( "RageWound6" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vWound7 < Attribute( "RageWound7" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vWound8 < Attribute( "RageWound8" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;

SamplerState RageSampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); >;

// Which way still water faces once a few waves from different directions have crossed it
float3 Ripples( float3 world )
{
	float2 at = world.xy / 39.37;
	// Bent a little, or the pattern would show
	at += sin( at.yx * 0.37 ) * 0.7;
	float blur = max( length( ddx( at ) ), length( ddy( at ) ) );
	float2 slope = 0;
	float angle = 0.7, size = 2.9;
	for ( int wave = 0; wave < 7; wave++ )
	{
		float2 way = float2( cos( angle ), sin( angle ) );
		float turns = 6.2832 / size;
		// Waves too far off to make out would only shimmer
		slope += way * cos( dot( at, way ) * turns + g_flTime * sqrt( turns ) * 1.1 + wave * 1.7 ) * 0.045 * saturate( 1.0 - blur * 2.0 / size );
		angle += 2.4;
		size *= 0.71;
	}
	return normalize( float3( -slope, 1.0 ) );
}

float Scatter( float3 at )
{
	at = frac( at * 0.1031 );
	at += dot( at, at.yzx + 33.33 );
	return frac( ( at.x + at.y ) * at.z );
}

// Smooth, and different everywhere
float Cloud( float3 at )
{
	float3 corner = floor( at ), part = frac( at );
	part = part * part * ( 3.0 - 2.0 * part );
	float4 near = float4( Scatter( corner ), Scatter( corner + float3( 1, 0, 0 ) ), Scatter( corner + float3( 0, 1, 0 ) ), Scatter( corner + float3( 1, 1, 0 ) ) );
	float4 far = float4( Scatter( corner + float3( 0, 0, 1 ) ), Scatter( corner + float3( 1, 0, 1 ) ), Scatter( corner + float3( 0, 1, 1 ) ), Scatter( corner + float3( 1, 1, 1 ) ) );
	float4 between = lerp( near, far, part.z );
	return lerp( lerp( between.x, between.y, part.x ), lerp( between.z, between.w, part.x ), part.y );
}

// How deep a point is in blood from one wound: below nothing outside, one at the hole itself
float Soaked( float3 at, float4 wound, float rough )
{
	if ( wound.w <= 0.0 ) return -1.0;
	float3 away = at - wound.xyz;
	// It runs down further than it spreads
	away.z *= away.z < 0.0 ? 0.55 : 1.25;
	return 1.0 - length( away ) / wound.w - rough;
}

// How wet it is somewhere, and in y how close to a hole
float2 Blood( float3 at )
{
	float rough = ( Cloud( at * 0.55 ) - 0.5 ) * 0.75 + ( Cloud( at * 1.9 ) - 0.5 ) * 0.4 + ( Cloud( at * 6.0 ) - 0.5 ) * 0.15;
	float deepest = max( max( Soaked( at, g_vWound1, rough ), Soaked( at, g_vWound2, rough ) ), max( Soaked( at, g_vWound3, rough ), Soaked( at, g_vWound4, rough ) ) );
	deepest = max( deepest, max( max( Soaked( at, g_vWound5, rough ), Soaked( at, g_vWound6, rough ) ), max( Soaked( at, g_vWound7, rough ), Soaked( at, g_vWound8, rough ) ) ) );
	return float2( smoothstep( 0.0, 0.16, deepest ), smoothstep( 0.35, 0.95, deepest ) );
}

// Something that has only just come into view comes in a few dots at a time, from when this says
DynamicCombo( D_RAGE_ARRIVES, 0..1, Sys( ALL ) );
// When it began, how many times a second it could be done, and whether it's going away instead
float4 g_vArrived < Attribute( "RageArrived" ); Default4( 0.0, 1.0, 0.0, 0.0 ); >;

void Arrive( float2 at )
{
#if ( D_RAGE_ARRIVES )
	float done = (g_flTime - g_vArrived.x) * g_vArrived.y;
	// Another clock than the one that was set by must never hide anything
	if ( done > -1.0 && done < 2.0 )
	{
		at = floor( at );
		done = saturate( done );
		if ( g_vArrived.z > 0.5 ) done = 1.0 - done;
		clip( done - frac( 52.9829189 * frac( dot( at, float2( 0.06711056, 0.00583715 ) ) ) ) * 0.99 - 0.001 );
	}
#endif
}

float3 Painted()
{
	if ( g_vPaint.a < 0.5 || g_vPaint1.a < 0.5 ) return g_vPaint.rgb;
	return g_vPaint.a < 1.5 ? g_vPaint1.rgb : g_vPaint.a < 2.5 ? g_vPaint2.rgb : g_vPaint.a < 3.5 ? g_vPaint3.rgb : g_vPaint4.rgb;
}

// Whether snow can lie on this at all
float g_flSnow < Default( 0.0 ); >;
// The part of the game's map where it always snows, in its own metres: the middle, how far it's deep, and where there's none any more
float4 g_vSnowZone < Attribute( "RageSnowZone" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
// How much there is everywhere else
float g_flSnowing < Attribute( "RageSnowing" ); Default( 0.0 ); >;
// Where on that map a cutscene's stage stands for, high above everything
float4 g_vSnowStage < Attribute( "RageSnowStage" ); Default4( 0.0, 0.0, 0.0, 0.0 ); >;
SamplerState SnowMapSampler < Filter( MIN_MAG_MIP_LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;
SamplerState SnowSampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); >;

// RDR1 puts snow over everything that's level enough, after it's been drawn, where a picture of the whole map says
void Snow( inout Material m, float3 world, float3 level )
{
	if ( g_flSnow <= 0.0 || g_vSnowZone.w + g_flSnowing <= 0.0 ) return;
	float2 at = -world.yx / 39.37 + ( world.z > 22000.0 ? g_vSnowStage.xy : 0.0 );
	float much = max( g_flSnowing, g_vSnowZone.w > 0.0 ? 1.0 - smoothstep( g_vSnowZone.z, g_vSnowZone.w, distance( at, g_vSnowZone.xy ) ) : 0.0 );
	if ( much <= 0.0 ) return;
	float mask = g_tSnowMap.Sample( SnowMapSampler, float2( at.x / 4096.0 + 1.0, at.y / 2048.0 ) ).r;
	mask *= mask * much;
	// The more there is, the steeper it can be and still have some
	float covers = clamp( mask * 1.6, 0.1, 1.0 );
	float up = lerp( level.z, m.Normal.z, 0.5 );
	float snow = saturate( mask * 10.0 ) * 0.85 * saturate( ( up - ( 1.0 - covers ) ) / covers * 1.4 );
	if ( snow <= 0.004 ) return;
	float3 bump = g_tSnowBump.Sample( SnowSampler, at * 0.5 ).rgb * 2.0 - 1.0;
	m.Normal = normalize( lerp( m.Normal, normalize( float3( -bump.y, -bump.x, max( bump.z, 0.2 ) ) ), saturate( snow * 1.2 ) ) );
	m.Albedo = lerp( m.Albedo, float3( 0.8, 0.83, 0.88 ), snow );
	m.Roughness = lerp( m.Roughness, 0.7, snow );
	m.Emission *= 1.0 - snow;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Arrive( i.vPositionSs.xy );
#if ( S_MODE_DEPTH && !S_ALPHA_TEST && !S_TRANSLUCENT )
	// Nothing about how it looks matters to a shadow, or to what's behind it
	return DepthNormals::Output( float3( 0.0, 0.0, 1.0 ) );
#endif
	Material m = Material::Init( i );
	float2 uv = i.vTextureCoords.xy;
	float4 color = g_tColor.Sample( RageSampler, uv );
	// White except on overlays, which take their colour from the model, and where something see-through fades out
	m.Albedo = color.rgb * SrgbGammaToLinear( i.vColor.rgb ) * SrgbGammaToLinear( Painted() );
	if ( g_flTinted > 0.5 ) m.Albedo *= SrgbGammaToLinear( i.vVertexColor.rgb );
	bool shaded = g_flShaded > 0.5;
	m.Opacity = saturate( color.a * g_flSolid ) * ( shaded ? 1.0 : i.vColor.a );
	m.Emission = m.Albedo * ( g_flGlow * ( g_flAtNight > 0.5 ? g_vLamps.y : g_vLamps.x ) );

	// DXT5 normals keep X in alpha, everything else keeps it in red
	float4 n = g_tNormal.Sample( RageSampler, uv );
	float3 normal;
	normal.xy = ( n.a < 0.999 ? n.ag : n.rg ) * 2.0 - 1.0;
	normal.z = sqrt( saturate( 1.0 - dot( normal.xy, normal.xy ) ) );
	m.Normal = TransformNormal( normal, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );

	float4 surface = g_tSpecular.Sample( RageSampler, uv );
	m.Roughness = lerp( 0.85, 0.35, surface.r );
	if ( g_vPaint.a > 0.0 ) m.Roughness = 0.3;
	m.Metalness = 0.0;
	m.AmbientOcclusion = shaded ? i.vColor.a : 1.0;
	if ( g_flSurface > 0.5 )
	{
		m.Roughness = clamp( surface.g, 0.12, 1.0 );
		m.Metalness = g_flSurface > 1.5 ? surface.r : 0.0;
		m.AmbientOcclusion *= surface.a;
	}
	if ( g_flHair > 1.5 )
	{
		// Hair is dielectric. Keep strand detail under grazing light and limit double occlusion.
		m.Roughness = clamp( 0.42 + 0.35 * surface.g, 0.42, 0.77 );
		m.Metalness = 0.0;
		m.Albedo = saturate( m.Albedo * 1.75 );
		m.AmbientOcclusion = lerp( 0.42, 1.0, m.AmbientOcclusion );
	}
	else if ( g_flHair > 0.0 )
	{
		m.Roughness = 0.95;
		m.Metalness = 0.6;
		m.Albedo *= 1.6;
		m.AmbientOcclusion = 0.65 * m.AmbientOcclusion;
	}
	if ( g_flWater > 0.0 )
	{
		m.Normal = Ripples( i.vPositionWithOffsetWs + g_vCameraPositionWs );
		m.Roughness = 0.12;
	}
	// They're filled from the first, so without that there are none
	if ( g_vWound1.w > 0.0 )
	{
		float2 blood = Blood( i.vModelled );
		// Cloth still shows through where it's thin
		m.Albedo = lerp( m.Albedo, m.Albedo * float3( 0.24, 0.02, 0.02 ) + lerp( float3( 0.028, 0.0012, 0.0012 ), float3( 0.009, 0.0006, 0.0006 ), blood.y ), blood.x * 0.94 );
		m.Roughness = lerp( m.Roughness, 0.34, blood.x );
	}
	if ( g_flBurnt > 0.0 )
	{
		m.Albedo = m.Albedo * 0.06 + float3( 0.006, 0.0055, 0.005 );
		m.Emission = 0;
		m.Roughness = 0.9;
	}
	m.TextureCoords = uv;
	Snow( m, i.vPositionWithOffsetWs + g_vCameraPositionWs, normalize( i.vNormalWs ) );
	return ShadingModelStandard::Shade( i, m );
}
#endif
