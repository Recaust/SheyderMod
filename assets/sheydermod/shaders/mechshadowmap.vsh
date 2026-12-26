#version 330 core
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: Mechanical-power shadow pass (vertex). Transforms the instanced mechanism
// meshes (per-vertex position/uv, per-instance model matrix) by the light's projection
// and view matrices during the shadow stage; only the data a depth + cutout pass needs
// is used.

layout(location = 0) in vec3 vertexPosition;
layout(location = 1) in vec2 uvIn;
layout(location = 5) in mat4 transform;

uniform mat4 projectionMatrix;
uniform mat4 modelViewMatrix;

out vec2 uv;

void main()
{
	vec4 worldPos = transform * vec4(vertexPosition, 1.0);
	gl_Position = projectionMatrix * (modelViewMatrix * worldPos);
	uv = uvIn;
}
