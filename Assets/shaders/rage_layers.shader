// HEADER: Description = "GTA V ground: four textures with their bumps, painted by its corners or by a picture";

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
	// How much light from all around gets there, two numbers for how much of each texture there is, and how much of that
	// is up to the corner and not the picture. If it's all up to the picture, a colour and then the light instead.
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

CreateInputTexture2D( TextureLayer, Srgb, 8, "", "_color", "Material", Default3( 1, 1, 1 ) );
CreateInputTexture2D( TextureBump, Linear, 8, "NormalizeNormals", "_normal", "Material", Default3( 0.5, 0.5, 1 ) );
CreateInputTexture2D( TexturePicture, Linear, 8, "", "_mask", "Material", Default3( 0, 0, 0 ) );
Texture2D g_tLayer1 < Channel( RGB, Box( TextureLayer ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tLayer2 < Channel( RGB, Box( TextureLayer ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tLayer3 < Channel( RGB, Box( TextureLayer ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tLayer4 < Channel( RGB, Box( TextureLayer ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
Texture2D g_tBump1 < Channel( RGB, Box( TextureBump ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tBump2 < Channel( RGB, Box( TextureBump ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tBump3 < Channel( RGB, Box( TextureBump ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tBump4 < Channel( RGB, Box( TextureBump ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
Texture2D g_tPicture < Channel( RGB, Box( TexturePicture ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
TextureAttribute( RepresentativeTexture, g_tLayer1 );

#include "sbox/pixel.slangh"

float g_flByPicture < Default( 0.0 ); >;
// For Red Dead Redemption 2's ground, whose corners say how much there is of every texture but the first, and whose picture
// is what colour the ground is from far above. How often each texture is repeated is a number of its own.
float g_flRed < Default( 0.0 ); >;
float4 g_vRepeats < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
// How much of the ground's colour is the picture's
static const float Tinge = 0.8;

SamplerState LayerSampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); >;
SamplerState PictureSampler < Filter( MIN_MAG_MIP_LINEAR ); AddressU( WRAP ); AddressV( WRAP ); >;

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

// One of the four, if there's enough of it to see. Most of the ground only has one or two anywhere.
void Layer( Texture2D colours, Texture2D bumps, float2 uv, float2 across, float2 down, float share, inout float3 colour, inout float2 bump )
{
	[branch]
	if ( share < 0.004 ) return;
	colour += colours.SampleGrad( LayerSampler, uv, across, down ).rgb * share;
	// DXT5 normals keep X in alpha, everything else keeps it in red
	float4 n = bumps.SampleGrad( LayerSampler, uv, across, down );
	bump += ( ( n.a < 0.999 ? n.ag : n.rg ) * 2.0 - 1.0 ) * share;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Arrive( i.vPositionSs.xy );
#if ( S_MODE_DEPTH && !S_TRANSLUCENT )
	// Nothing about how it looks matters to a shadow, or to what's behind it
	return DepthNormals::Output( float3( 0.0, 0.0, 1.0 ) );
#endif
	Material m = Material::Init( i );
	[branch]
	if ( g_flRed > 0.5 )
	{
		float2 at = i.vTextureCoords.zw;
		float2 over = ddx( at ), under = ddy( at );
		float4 much = float4( saturate( 1.0 - dot( i.vColor.rgb, 1.0 ) ), i.vColor.rgb );
		much /= max( dot( much, 1.0 ), 0.001 );
		float3 seen = 0;
		float2 lean = 0;
		Layer( g_tLayer1, g_tBump1, at * g_vRepeats.x, over * g_vRepeats.x, under * g_vRepeats.x, much.x, seen, lean );
		Layer( g_tLayer2, g_tBump2, at * g_vRepeats.y, over * g_vRepeats.y, under * g_vRepeats.y, much.y, seen, lean );
		Layer( g_tLayer3, g_tBump3, at * g_vRepeats.z, over * g_vRepeats.z, under * g_vRepeats.z, much.z, seen, lean );
		Layer( g_tLayer4, g_tBump4, at * g_vRepeats.w, over * g_vRepeats.w, under * g_vRepeats.w, much.w, seen, lean );
		// What each looks like as a whole, which is what the picture's colour takes the place of
		float3 whole = g_tLayer1.SampleLevel( LayerSampler, at, 12.0 ).rgb * much.x + g_tLayer2.SampleLevel( LayerSampler, at, 12.0 ).rgb * much.y + g_tLayer3.SampleLevel( LayerSampler, at, 12.0 ).rgb * much.z + g_tLayer4.SampleLevel( LayerSampler, at, 12.0 ).rgb * much.w;
		float3 from = SrgbGammaToLinear( g_tPicture.Sample( PictureSampler, i.vTextureCoords.xy ).rgb );
		m.Albedo = saturate( lerp( seen, seen * from / max( whole, 0.015 ), Tinge ) );
		m.Opacity = 1.0;
		m.Normal = TransformNormal( float3( lean, sqrt( saturate( 1.0 - dot( lean, lean ) ) ) ), i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		m.Roughness = 0.94;
		m.Metalness = 0.0;
		m.AmbientOcclusion = 1.0;
		m.TextureCoords = at;
		return ShadingModelStandard::Shade( i, m );
	}
	float2 uv = i.vTextureCoords.xy;
	float2 across = ddx( uv ), down = ddy( uv );
	float2 painted = g_tPicture.Sample( PictureSampler, i.vTextureCoords.zw ).gb;
	bool all = g_flByPicture > 0.5;
	float2 where = all ? painted : lerp( painted, i.vColor.gb, i.vColor.a );
	float4 share = float4( ( 1.0 - where.x ) * ( 1.0 - where.y ), ( 1.0 - where.x ) * where.y, where.x * ( 1.0 - where.y ), where.x * where.y );
	float3 colour = 0;
	float2 bump = 0;
	Layer( g_tLayer1, g_tBump1, uv, across, down, share.x, colour, bump );
	Layer( g_tLayer2, g_tBump2, uv, across, down, share.y, colour, bump );
	Layer( g_tLayer3, g_tBump3, uv, across, down, share.z, colour, bump );
	Layer( g_tLayer4, g_tBump4, uv, across, down, share.w, colour, bump );
	m.Albedo = all ? colour * SrgbGammaToLinear( i.vColor.rgb ) : colour;
	m.Opacity = 1.0;
	float3 normal = float3( bump, sqrt( saturate( 1.0 - dot( bump, bump ) ) ) );
	m.Normal = TransformNormal( normal, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
	m.Roughness = 0.92;
	m.Metalness = 0.0;
	m.AmbientOcclusion = all ? i.vColor.a : i.vColor.r;
	m.TextureCoords = uv;
	return ShadingModelStandard::Shade( i, m );
}
#endif
