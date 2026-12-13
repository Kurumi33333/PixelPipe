#ifndef ECHO_WIND_INCLUDED
#define ECHO_WIND_INCLUDED
float4 _EchoWind;
float4 _EchoGustA, _EchoGustB;

float EchoWindTime() { return _EchoWind.x > 0 ? _EchoWind.w : _Time.y; }
float2 EchoWindDir() { return _EchoWind.x > 0 ? normalize(_EchoWind.xy) : float2(.92,.39); }
float EchoGust(float2 xz, float spread)
{
    float phase = dot(xz, _EchoWind.xy) - _EchoWind.w * _EchoWind.z;
    float2 d = frac(phase + float2(_EchoGustA.x, _EchoGustB.x) + .5) - .5;
    d *= float2(_EchoGustA.y, _EchoGustB.y) / spread;
    return _EchoWind.x > 0 ? dot(exp(-d*d), float2(_EchoGustA.z, _EchoGustB.z)) : 0;
}
float EchoBend(float2 xz, float phase)
{
    float t = EchoWindTime();
    float ripple = sin(3.1*t - dot(xz, float2(.9,.225)) + phase*6.28);
    return .09 + .17*ripple + .13*sin(1.7*t - dot(xz, float2(.33,.0825)) + phase*6.28)
        + EchoGust(xz, 1.22) * (.84 + .11*ripple);
}
#endif
