// HEADER: Description = "The sky over RAGE maps";
// HEADER: Version = 1;

#include "sbox/pass.slangh"

Mode( Forward );

#include "sbox/features.slangh"
#include "sbox/system.slangh"
#include "sbox/shading.slangh"

struct VS_INPUT
{
	float4 vPositionOs : POSITION < Semantic( PosXyz ); >;
};

struct PS_INPUT
{
	float3 vRay : TEXCOORD1;
	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

#define IS_SPRITECARD 1

[shader( "vertex" )] PS_INPUT MainVs( const VS_INPUT i )
{
	PS_INPUT o;
	o.vRay = i.vPositionOs.xyz;
	o.vPositionPs = Position3WsToPs( g_vCameraPositionWs.xyz + i.vPositionOs.xyz * ( g_flNearPlane + g_flFarPlane ) );
	return o;
}

RenderState( CullMode, NONE );
RenderState( DepthWriteEnable, false );
RenderState( DepthEnable, true );
RenderState( DepthFunc, GREATER_EQUAL );

BoolAttribute( sky, true );

// What lights things and shows in their reflections. Too small to look at.
CreateInputTextureCube( SkyTexture, Linear, 8, "", "", "Texture", Default3( 1.0, 1.0, 1.0 ) );
CreateTextureCube( g_tSkyTexture ) < Channel( RGB, Box( SkyTexture ), Linear ); OutputFormat( RGBA16161616F ); SrgbRead( false ); >;

CreateInputTexture2D( TextureMoon, Srgb, 8, "", "", "Material", Default4( 0.0, 0.0, 0.0, 0.0 ) );
CreateInputTexture2D( TextureStars, Srgb, 8, "", "", "Material", Default4( 0.0, 0.0, 0.0, 0.0 ) );
Texture2D g_tMoon < Channel( RGBA, Box( TextureMoon ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tStars < Channel( RGBA, Box( TextureStars ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;

// For GTA V, whose sky isn't the same all around: all of it, and what's far away fades into in each direction
CreateInputTextureCube( DomeTexture, Linear, 8, "", "", "Texture", Default3( 0.0, 0.0, 0.0 ) );
CreateInputTextureCube( FarTexture, Linear, 8, "", "", "Texture", Default3( 0.0, 0.0, 0.0 ) );
CreateTextureCube( g_tDome ) < Channel( RGB, Box( DomeTexture ), Linear ); OutputFormat( RGBA16161616F ); SrgbRead( false ); >;
CreateTextureCube( g_tFar ) < Channel( RGB, Box( FarTexture ), Linear ); OutputFormat( RGBA16161616F ); SrgbRead( false ); >;
float g_flPainted < Default( 0.0 ); >;

// Straight up, by the horizon, and what everything far away fades into
float3 g_vZenith < Default3( 0.2, 0.4, 0.8 ); >;
float3 g_vHorizon < Default3( 0.7, 0.8, 0.9 ); >;
float3 g_vHaze < Default3( 0.7, 0.8, 0.9 ); >;
// How quickly one becomes the other
float g_flRise < Default( 3.0 ); >;
float3 g_vSunDirection < Default3( 0.0, 0.5, 0.8 ); >;
float3 g_vSunColor < Default3( 1.0, 0.9, 0.7 ); >;
// The colour of the sky around the sun, and across the whole of that side when it's low
float3 g_vGlow < Default3( 0.3, 0.2, 0.1 ); >;
float3 g_vSunset < Default3( 0.0, 0.0, 0.0 ); >;
float g_flSunSize < Default( 0.012 ); >;
float3 g_vCloudLit < Default3( 1.0, 1.0, 1.0 ); >;
float3 g_vCloudDark < Default3( 0.5, 0.5, 0.6 ); >;
// How much of the sky they cover, how soft their edges are, how big they are and how fast they go
float4 g_vClouds < Default4( 0.4, 0.3, 1.0, 1.0 ); >;
float3 g_vMoonDirection < Default3( 0.0, 0.5, 0.8 ); >;
float g_flMoon < Default( 0.0 ); >;
float g_flStars < Default( 0.0 ); >;

SamplerState SkySampler < Filter( LINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;

struct PS_OUTPUT
{
	float4 vColor0 : SV_Target0;
};

float Spot( float2 at )
{
	float3 p = frac( float3( at.xyx ) * 0.1031 );
	p += dot( p, p.yzx + 33.33 );
	return frac( ( p.x + p.y ) * p.z );
}

float Smooth( float2 at )
{
	float2 corner = floor( at ), part = frac( at );
	part = part * part * part * ( part * ( part * 6.0 - 15.0 ) + 10.0 );
	return lerp( lerp( Spot( corner ), Spot( corner + float2( 1, 0 ) ), part.x ), lerp( Spot( corner + float2( 0, 1 ) ), Spot( corner + float2( 1, 1 ) ), part.x ), part.y );
}

float Billow( float2 at, int octaves )
{
	float sum = 0, size = 0.5;
	for ( int i = 0; i < octaves; i++ )
	{
		sum += Smooth( at ) * size;
		// Turned a little each time, or it would line up with itself
		at = float2( at.x * 1.62 - at.y * 1.21, at.x * 1.21 + at.y * 1.62 ) + 17.3;
		size *= 0.5;
	}
	return sum / ( 1.0 - size * 2.0 );
}

[shader( "pixel" )] PS_OUTPUT MainPs( PS_INPUT i )
{
	PS_OUTPUT o;
	float3 ray = normalize( i.vRay );
	float up = max( ray.z, 0.0 );
	float towards = dot( ray, g_vSunDirection );

	bool painted = g_flPainted > 0.5;
	float3 horizon = g_vHorizon, haze = g_vHaze;
	if ( painted )
	{
		horizon = TexCubeLevel( g_tDome, normalize( float3( ray.xy, 0.06 ) ), 0 ).rgb;
		haze = TexCubeLevel( g_tFar, normalize( float3( ray.xy, clamp( ray.z, -0.2, 0.05 ) ) ), 0 ).rgb;
	}
	float3 sky = painted ? TexCubeLevel( g_tDome, ray, 0 ).rgb : lerp( g_vZenith, g_vHorizon, exp( -up * g_flRise ) );

	// The side the sun is on, more so the lower it is
	float side = saturate( dot( normalize( ray.xy + 0.0001 ), normalize( g_vSunDirection.xy + 0.0001 ) ) * 0.5 + 0.5 );
	sky += g_vSunset * ( side * side * exp( -up * 4.5 ) );
	float halo = saturate( towards );
	sky += g_vGlow * ( pow( halo, 6.0 ) * 0.35 + pow( halo, 40.0 ) * 0.7 + pow( halo, 600.0 ) * 1.6 );

	float open = 1.0;
	if ( g_flStars > 0.0 && ray.z > 0.0 )
	{
		float2 at = ray.xy / ( 0.35 + ray.z );
		float3 stars = g_tStars.SampleLevel( SkySampler, at * 2.2, 0 ).rgb;
		sky += stars * stars * ( g_flStars * smoothstep( 0.02, 0.3, ray.z ) );
	}

	float disc = smoothstep( cos( g_flSunSize * 1.35 ), cos( g_flSunSize ), towards );
	float3 sun = g_vSunColor * disc;
	if ( g_flMoon > 0.0 )
	{
		float3 right = normalize( cross( g_vMoonDirection, float3( 0.0, 0.0, 1.0 ) ) );
		float3 above = cross( right, g_vMoonDirection );
		float2 at = float2( dot( ray, right ), dot( ray, above ) ) / 0.034;
		float ahead = dot( ray, g_vMoonDirection );
		if ( ahead > 0.0 && max( abs( at.x ), abs( at.y ) ) < 1.0 )
		{
			float4 moon = g_tMoon.SampleLevel( SkySampler, float2( at.x, -at.y ) * 0.5 + 0.5, 0 );
			float within = smoothstep( 1.0, 0.9, length( at ) );
			sky = lerp( sky, moon.rgb * g_flMoon, within * saturate( max( moon.a, 0.6 ) ) * saturate( g_flMoon ) );
		}
		sky += float3( 0.5, 0.6, 0.8 ) * ( g_flMoon * 0.05 * pow( saturate( ahead ), 180.0 ) );
	}

	if ( ray.z > 0.004 && g_vClouds.x > 0.0 )
	{
		// A flat layer overhead, so they get smaller and closer together towards the horizon
		float2 at = ray.xy / ( ray.z + 0.09 ) * 1.35 / max( g_vClouds.z, 0.1 );
		float2 wind = float2( 0.0042, 0.0021 ) * g_flTime * g_vClouds.w;
		float2 warp = float2( Smooth( at * 1.3 + wind + 3.1 ), Smooth( at * 1.3 - wind + 9.7 ) ) - 0.5;
		float2 base = at + wind + warp * 0.35;
		float thick = Billow( base * 1.4, 6 );
		float edge = 1.0 - g_vClouds.x;
		float cover = smoothstep( edge, edge + 0.06 + g_vClouds.y * 0.4, thick );
		// Lit from the side the sun is on
		float ahead = Billow( base * 1.4 + g_vSunDirection.xy * 0.16, 4 );
		float lit = saturate( 0.62 + ( thick - ahead ) * 2.6 );
		float deep = smoothstep( edge + 0.05, edge + 0.6, thick );
		float3 cloud = lerp( g_vCloudDark, g_vCloudLit, lit * ( 1.0 - deep * 0.55 ) );
		cloud += g_vGlow * ( pow( halo, 10.0 ) * ( 1.0 - deep ) * 0.8 );
		// They go into the haze like everything else does
		float clear = smoothstep( 0.0, 0.22, ray.z );
		cloud = lerp( horizon, cloud, clear );
		cover *= smoothstep( 0.004, 0.09, ray.z );
		sky = lerp( sky, cloud, cover * 0.96 );
		open = 1.0 - cover;
	}
	sky += sun * open;

	// The bottom of it is what the map disappears into
	sky = lerp( haze, sky, smoothstep( painted ? -0.01 : -0.005, painted ? 0.13 : 0.075, ray.z ) );
	// Keeps the picture that lights the map with the material
	sky += TexCubeLevel( g_tSkyTexture, ray, 0 ).rgb * 0.00001;

	o.vColor0 = float4( max( sky, 0.0 ), 1.0 );
	return o;
}
