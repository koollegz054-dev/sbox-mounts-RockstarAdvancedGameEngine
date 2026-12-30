// HEADER: Description = "How GTA IV, RDR1 and GTA V turn light into a picture";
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

// How much light it takes in, and how much there has to be for plain white
float g_flExposure < Default( 0.4 ); >;
float g_flWhite < Default( 9.0 ); >;
float3 g_vTint < Default3( 1.0, 1.0, 1.0 ); >;
float g_flSaturation < Default( 1.0 ); >;
float g_flContrast < Default( 0.0 ); >;
float g_flGamma < Default( 1.0 ); >;
// GTA V has a curve like that of film, which takes six numbers. Then one if it's this.
float4 g_vFilm < Default4( 0.22, 0.3, 0.1, 0.2 ); >;
float4 g_vFilmEnd < Default4( 0.01, 0.3, 0.0, 0.0 ); >;

float3 Film( float3 x )
{
	return ( x * ( g_vFilm.x * x + g_vFilm.z * g_vFilm.y ) + g_vFilm.w * g_vFilmEnd.x ) / ( x * ( g_vFilm.x * x + g_vFilm.y ) + g_vFilm.w * g_vFilmEnd.y ) - g_vFilmEnd.x / g_vFilmEnd.y;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float4 seen = g_tColorBuffer.SampleLevel( g_sBilinearClamp, CalculateViewportUv( i.vPositionSs.xy ), 0 );
	float3 light = max( seen.rgb, 0.0 ) * g_flExposure;
	float3 shown;
	if ( g_vFilmEnd.z > 0.5 ) shown = saturate( 2.0 * g_vTint * Film( light ) / Film( g_flWhite.xxx ).x );
	else shown = saturate( 2.0 * g_vTint * ( light / g_flWhite + 1.0 ) * light / ( light + 1.0 ) );
	float bright = dot( shown, float3( 0.2125, 0.7154, 0.0721 ) );
	shown = saturate( lerp( bright.xxx, shown, g_flSaturation ) );
	// Darker darks and brighter brights, with the middle left where it is
	shown = saturate( shown - g_flContrast * shown * ( shown - 1.0 ) * ( shown - 0.5 ) );
	shown = pow( max( shown, 0.00001 ), g_flGamma );
	return float4( shown, seen.a );
}
