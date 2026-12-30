// HEADER: Description = "What GTA V's three leads see while they use what only they can do";
// HEADER: Version = 1;

#include "sbox/pass.slangh"

Mode( Default );
Mode( Forward );

#include "sbox/post/shared.slangh"

struct VertexInput
{
	float3 vPositionOs : POSITION < Semantic( PosXyz ); >;
	float2 vTexCoord : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float2 uv : TEXCOORD0;
	float4 vPositionPs : SV_Position;
	property float4 vPositionSs { get { return vPositionPs; } }
};

[shader( "vertex" )] PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.vPositionPs = float4( i.vPositionOs.xy, 0.0, 1.0 );
	o.uv = i.vTexCoord;
	return o;
}

#include "sbox/post/common.slangh"

RenderState( DepthEnable, false );
RenderState( DepthWriteEnable, false );

Texture2D g_tColorBuffer < Attribute( "ColorBuffer" ); SrgbRead( true ); >;

// How much of all this there is
float g_flShare < Default( 0.0 ); >;
// What the brights and the darks are tinted with, and how bright something is before it counts as the first
float3 g_vBright < Default3( 1.0, 1.0, 1.0 ); >;
float3 g_vDark < Default3( 1.0, 1.0, 1.0 ); >;
float g_flCutoff < Default( 1.0 ); >;
float g_flSaturation < Default( 1.0 ); >;
// The colour of the edges, how far in they come and how suddenly
float3 g_vEdge < Default3( 0.0, 0.0, 0.0 ); >;
float g_flEdgeSize < Default( 10.0 ); >;
float g_flEdgeContrast < Default( 0.0 ); >;
// How much the picture bulges, how grainy it is and how much brighter for the moment it starts
float g_flBulge < Default( 0.0 ); >;
float g_flGrain < Default( 0.0 ); >;
float g_flFlash < Default( 0.0 ); >;
// Tinting takes light away, and the game opens its lens a little for that
float g_flLift < Default( 1.0 ); >;
float g_flSeed < Default( 0.0 ); >;

float Grain( float2 at )
{
	return frac( sin( dot( at + g_flSeed, float2( 12.9898, 78.233 ) ) ) * 43758.5453 );
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = CalculateViewportUv( i.vPositionSs.xy );
	float2 off = uv - 0.5;
	float2 from = float2( 0.5, 0.5 ) + off * ( 1.0 + g_flBulge * g_flShare * dot( off, off ) );
	float4 seen = g_tColorBuffer.SampleLevel( g_sBilinearClamp, from, 0 );
	float3 plain = max( seen.rgb, 0.0 );

	float bright = dot( plain, float3( 0.2125, 0.7154, 0.0721 ) );
	float3 shown = lerp( bright.xxx, plain, g_flSaturation );
	shown *= lerp( g_vDark, g_vBright, saturate( bright * g_flCutoff ) );

	float edge = pow( saturate( uv.x * ( 1.0 - uv.x ) * uv.y * ( 1.0 - uv.y ) * g_flEdgeSize + 0.00001 ), g_flEdgeContrast );
	shown *= lerp( g_vEdge, float3( 1.0, 1.0, 1.0 ), edge );
	float speck = ( Grain( i.vPositionSs.xy ) - 0.5 ) * g_flGrain * ( 0.12 + bright );
	shown += float3( speck, speck, speck );
	shown = max( shown, 0.0 ) * g_flLift * ( 1.0 + g_flFlash );
	return float4( saturate( lerp( plain, shown, g_flShare ) ), seen.a );
}
