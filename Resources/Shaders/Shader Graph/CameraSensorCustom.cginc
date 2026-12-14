#ifndef AGX_CAMERA_SENSOR_CUSTOM_INCLUDED
#define AGX_CAMERA_SENSOR_CUSTOM_INCLUDED

// Set per camera by AGXCameraPostProcessing. The Brown-Conrady inputs remain on the graph.
float _AGXDistortionModel;
float4 _AGXFisheyeCoefficients;
float2 _AGXDoubleSphereCoefficients;
float4 _AGXImagePlane;
float4 _AGXImagePositionDomain;
float _AGXHasRayEnterDirections;
Texture2D<float4> _AGXRayEnterDirections;

void undistortedPointBrownConrady_float(float2 uv, float k1, float k2, float k3, float p1, float p2, out float2 distorted)
{
    // Brown-Conrady coordinates are relative to the image center.
    uv -= 0.5;
    float2 p = uv;
    for (int i = 0; i < 10; ++i) {
        float r2 = p.x*p.x + p.y*p.y;

        float L = 1.0 + r2*(k1 + r2*(k2 + r2*k3));

        float dx = 2.0*p1*p.x*p.y + p2*(r2 + 2.0*p.x*p.x);
        float dy = 2.0*p2*p.x*p.y + p1*(r2 + 2.0*p.y*p.y);

        float2 pNext = float2((uv.x - dx) / L, (uv.y - dy) / L);

        float cx = abs(pNext.x - p.x);
        float cy = abs(pNext.y - p.y);
        p = pNext;

        if (abs(cx) < 1e-4 && abs(cy) < 1e-4) // This should be ok up to 1e4 resolution
            break;
    }

    distorted = p + 0.5;
}

bool undistortKannalaBrandt(float2 image, out float3 direction)
{
    direction = float3(0, 0, 1);
    float radius = length(image);
    if (radius < 1e-7)
        return true;

    float4 k = _AGXFisheyeCoefficients;
    float theta = radius;
    for (int i = 0; i < 10; ++i) {
        float t2 = theta * theta;
        float residual = theta * (1 + t2 * (k.x + t2 * (k.y + t2 * (k.z + t2 * k.w)))) - radius;
        float derivative = 1 + t2 * (3 * k.x + t2 * (5 * k.y + t2 * (7 * k.z + t2 * 9 * k.w)));
        if (derivative <= 0)
            return false;
        theta -= residual / derivative;
        if (abs(residual) < 1e-6)
            break;
    }
    float t2 = theta * theta;
    float residual = theta * (1 + t2 * (k.x + t2 * (k.y + t2 * (k.z + t2 * k.w)))) - radius;
    if (abs(residual) > 1e-5 || theta < 0 || theta >= 1.570796327)
        return false;
    direction = float3(image * (sin(theta) / radius), cos(theta));
    return true;
}

bool undistortUsenkoDemmel(float2 image, out float3 direction)
{
    direction = float3(0, 0, 1);
    float xi = _AGXDoubleSphereCoefficients.x;
    float alpha = _AGXDoubleSphereCoefficients.y;
    float r2 = dot(image, image);
    float radicand = 1 - (2 * alpha - 1) * r2;
    if (radicand < 0)
        return false;
    float denominator = alpha * sqrt(radicand) + 1 - alpha;
    if (abs(denominator) < 1e-7)
        return false;
    float mz = (1 - alpha * alpha * r2) / denominator;
    float scaleRadicand = mz * mz + (1 - xi * xi) * r2;
    if (scaleRadicand < 0 || mz * mz + r2 < 1e-7)
        return false;
    float scale = (mz * xi + sqrt(scaleRadicand)) / (mz * mz + r2);
    direction = float3(scale * image, scale * mz - xi);
    return direction.z > 1e-7;
}

bool isUnreachedDirection(float3 direction)
{
    return dot(direction, direction) < 1e-12 ||
           (direction.x == 0 && direction.y == 0 && direction.z > 0);
}

bool undistortLookupTable(float2 image, out float3 direction)
{
    direction = float3(0, 0, 1);
    float2 size = _AGXImagePositionDomain.zw - _AGXImagePositionDomain.xy;
    if (_AGXHasRayEnterDirections == 0 || any(size <= 0) ||
        any(image < _AGXImagePositionDomain.xy) || any(image > _AGXImagePositionDomain.zw))
        return false;
    uint width, height;
    _AGXRayEnterDirections.GetDimensions(width, height);
    float2 position = (image - _AGXImagePositionDomain.xy) / size * float2(width, height) - 0.5;
    int2 lower = (int2)floor(position);
    float2 fraction = frac(position);
    int2 last = int2(width, height) - 1;
    float3 a = _AGXRayEnterDirections.Load(int3(clamp(lower, 0, last), 0)).rgb;
    float3 b = _AGXRayEnterDirections.Load(int3(clamp(lower + int2(1, 0), 0, last), 0)).rgb;
    float3 c = _AGXRayEnterDirections.Load(int3(clamp(lower + int2(0, 1), 0, last), 0)).rgb;
    float3 d = _AGXRayEnterDirections.Load(int3(clamp(lower + 1, 0, last), 0)).rgb;
    if (isUnreachedDirection(a) || isUnreachedDirection(b) || isUnreachedDirection(c) || isUnreachedDirection(d))
        return false;
    // Maps use negative Z forward; the analytic shader functions use positive Z forward.
    direction = lerp(lerp(a, b, fraction.x), lerp(c, d, fraction.x), fraction.y);
    direction.z = -direction.z;
    return direction.z > 1e-7;
}

void undistortedPointLensDistortion_float(float2 uv, float k1, float k2, float k3, float p1, float p2,
                                         out float2 distorted, out float valid)
{
    distorted = uv;
    valid = 1;
    if (_AGXDistortionModel == 1) {
        undistortedPointBrownConrady_float(uv, k1, k2, k3, p1, p2, distorted);
        return;
    }
    if (_AGXDistortionModel == 0)
        return;

    float2 image = uv * _AGXImagePlane.xy + _AGXImagePlane.zw;
    float3 direction = float3(0, 0, 1);
    bool reached = false;
    if (_AGXDistortionModel == 2)
        reached = undistortKannalaBrandt(image, direction);
    else if (_AGXDistortionModel == 3)
        reached = undistortUsenkoDemmel(image, direction);
    else if (_AGXDistortionModel == 4)
        reached = undistortLookupTable(image, direction);
    if (!reached || any(abs(_AGXImagePlane.xy) < 1e-7)) {
        valid = 0;
        return;
    }
    distorted = (direction.xy / direction.z - _AGXImagePlane.zw) / _AGXImagePlane.xy;
    valid = all(distorted >= 0) && all(distorted <= 1) ? 1 : 0;
}

void sampleDistortedImage_float(UnityTexture2D source, float2 uv, float valid, out float4 rgba, out float alpha)
{
    rgba = valid > 0 ? SAMPLE_TEXTURE2D(source.tex, source.samplerstate, uv) : float4(0, 0, 0, 1);
    alpha = rgba.a;
}

#endif
