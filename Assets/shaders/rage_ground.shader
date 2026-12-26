// HEADER: Description = "RDR1 ground: textures painted by two pictures, with rock or road over them";

#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"
Feature( F_TRANSLUCENT, 0..1, "Translucent" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );
Mode( ToolsShadingComplexity, "tools_shading_complexity.shader" );

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	// The ground's tint, and how much of the rock or road shows
	float4 vColor : COLOR0 < Semantic( Color ); >;
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
	float4 vColor : COLOR0;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vTextureCoords = float4( v.vTexCoord.xy, v.vTexCoord2.xy );
	i.vColor = v.vColor;
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );

CreateInputTexture2D( TextureColor, Linear, 8, "", "_color", "Material", Default3( 1, 1, 1 ) );
CreateInputTexture2D( TextureNormal, Linear, 8, "NormalizeNormals", "_normal", "Material", Default3( 0.5, 0.5, 1 ) );
CreateInputTexture2D( TextureLayer, Linear, 8, "", "_layer", "Material", Default3( 1, 1, 1 ) );
CreateInputTexture2D( TextureMask, Linear, 8, "", "_mask", "Material", Default3( 0, 0, 0 ) );
Texture2D g_tColor < Channel( RGB, Box( TextureColor ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tNormal < Channel( RGB, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tLayer1 < Channel( RGB, Box( TextureLayer ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tLayer2 < Channel( RGB, Box( TextureLayer ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tLayer3 < Channel( RGB, Box( TextureLayer ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tLayer4 < Channel( RGB, Box( TextureLayer ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tLayer5 < Channel( RGB, Box( TextureLayer ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tLayer6 < Channel( RGB, Box( TextureLayer ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tMask1 < Channel( RGB, Box( TextureMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tMask2 < Channel( RGB, Box( TextureMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
TextureAttribute( RepresentativeTexture, g_tColor );

#include "sbox/pixel.slangh"

// Two scales, then two offsets
float4 g_vRepeat < Default4( 1, 1, 0, 0 ); >;
float4 g_vMask1 < Default4( 1, 1, 0, 0 ); >;
float4 g_vMask2 < Default4( 1, 1, 0, 0 ); >;

SamplerState GroundSampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); >;
SamplerState MaskSampler < Filter( MIN_MAG_MIP_LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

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

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Arrive( i.vPositionSs.xy );
#if ( S_MODE_DEPTH && !S_ALPHA_TEST && !S_TRANSLUCENT )
	// Nothing about how it looks matters to a shadow, or to what's behind it
	return DepthNormals::Output( float3( 0.0, 0.0, 1.0 ) );
#endif
	Material m = Material::Init( i );
	float2 place = i.vTextureCoords.xy;
	float2 over = i.vTextureCoords.zw;
	float shown = i.vColor.a;

	float2 uv = place * g_vRepeat.xy + g_vRepeat.zw;
	// Blue is for the first texture of the three, then green, then red
	float3 a = g_tMask1.Sample( MaskSampler, place * g_vMask1.xy + g_vMask1.zw ).bgr;
	float3 b = g_tMask2.Sample( MaskSampler, place * g_vMask2.xy + g_vMask2.zw ).bgr;
	// Ground with only four textures gives the last whatever is left
	b.x += saturate( 1.0 - dot( a, 1.0 ) - dot( b, 1.0 ) );
	float3 ground = g_tLayer1.Sample( GroundSampler, uv ).rgb * a.x + g_tLayer2.Sample( GroundSampler, uv ).rgb * a.y + g_tLayer3.Sample( GroundSampler, uv ).rgb * a.z
		+ g_tLayer4.Sample( GroundSampler, uv ).rgb * b.x + g_tLayer5.Sample( GroundSampler, uv ).rgb * b.y + g_tLayer6.Sample( GroundSampler, uv ).rgb * b.z;
	ground /= max( dot( a, 1.0 ) + dot( b, 1.0 ), 0.001 );

	float3 top = g_tColor.Sample( GroundSampler, over ).rgb;
#if ( S_TRANSLUCENT )
	m.Albedo = top * top * i.vColor.rgb;
	m.Opacity = shown;
#else
	// The game squares these to make them linear, and its tint already is
	m.Albedo = lerp( ground * ground, top * top, shown ) * i.vColor.rgb;
	m.Opacity = 1.0;
#endif

	// DXT5 normals keep X in alpha, everything else keeps it in red
	float4 n = g_tNormal.Sample( GroundSampler, over );
	float3 normal;
	normal.xy = ( ( n.a < 0.999 ? n.ag : n.rg ) * 2.0 - 1.0 ) * shown;
	normal.z = sqrt( saturate( 1.0 - dot( normal.xy, normal.xy ) ) );
	m.Normal = TransformNormal( normal, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );

	m.Roughness = 0.95;
	m.Metalness = 0.0;
	m.AmbientOcclusion = 1.0;
	m.TextureCoords = uv;
	return ShadingModelStandard::Shade( i, m );
}
#endif
