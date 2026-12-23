using System;
using System.Collections.Generic;
using System.Linq;
using CP;
using UnityEngine;

namespace UTJ
{
	public class SpringBone : global::UnityEngine.MonoBehaviour
	{
		public enum CollisionStatus
		{
			NoCollision,
			HeadIsEmbedded,
			TailCollision
		}

		[global::UnityEngine.RangeAttribute(0f, 5000f)]
		public float stiffnessForce = 0.01f;

		[global::UnityEngine.RangeAttribute(0f, 1f)]
		public float dragForce = 0.4f;

		public global::UnityEngine.Vector3 springForce;

		[global::UnityEngine.RangeAttribute(0f, 1f)]
		public float windInfluence;

		[global::UnityEngine.RangeAttribute(0f, 1500f)]
		public float SpringConstant = 0.5f;

		public global::UnityEngine.Transform pivotNode;

		public float angularStiffness;

		public AngleLimits yAngleLimits;

		public AngleLimits zAngleLimits;

		public global::UnityEngine.Transform[] lengthLimitTargets;

		[global::UnityEngine.RangeAttribute(0f, 0.5f)]
		public float radius;

		public SpringSphereCollider[] sphereColliders;

		public SpringCapsuleCollider[] capsuleColliders;

		public SpringPanelCollider[] panelColliders;

		private SpringManager manager;

		private global::UnityEngine.Vector3 boneAxis;

		private float springLength;

		private global::UnityEngine.Quaternion skinAnimationLocalRotation;

		private global::UnityEngine.Quaternion initialLocalRotation;

		private global::UnityEngine.Quaternion actualLocalRotation;

		private global::UnityEngine.Vector3 currTipPos;

		private global::UnityEngine.Vector3 prevTipPos;

		private float[] lengthsToLimitTargets;

		private float appliedLengthScale;

		private global::UnityEngine.Transform localTransform;

		private global::UnityEngine.Transform parentTransform;

		private global::UnityEngine.Vector3 cachedPosition;

		private global::UnityEngine.Vector3 movement;

		private global::UnityEngine.Vector3 angleForward;

		private global::UnityEngine.Vector3 angleBack;

		private global::UnityEngine.Vector3 angleDown;

		private bool hasPivotNode;

		public global::UnityEngine.Vector3 CurrentTipPosition => currTipPos;

		public void Initialize(SpringManager owner)
		{
			manager = owner;
			localTransform = base.transform;
			parentTransform = localTransform.parent;
			global::UnityEngine.Vector3 position = ComputeChildPosition();
			global::UnityEngine.Vector3 vector = localTransform.InverseTransformPoint(position);
			float z;
			float y;
			float x;
			if ((float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y)) > 1E-05f)
			{
				float num = vector.x / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y));
				float num2 = vector.y / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y));
				z = vector.z / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y));
				y = num2;
				x = num;
			}
			else
			{
				x = global::UnityEngine.Vector3.zero.x;
				y = global::UnityEngine.Vector3.zero.y;
				z = global::UnityEngine.Vector3.zero.z;
			}
			global::UnityEngine.Transform transform = localTransform;
			boneAxis = new global::UnityEngine.Vector3
			{
				x = x,
				y = y,
				z = z
			};
			global::UnityEngine.Quaternion localRotation = transform.localRotation;
			SpringSphereCollider[] source = sphereColliders;
			initialLocalRotation = localRotation;
			actualLocalRotation = initialLocalRotation;
			sphereColliders = source.Where((SpringSphereCollider item) => item != null).ToArray();
			capsuleColliders = capsuleColliders.Where((SpringCapsuleCollider item) => item != null).ToArray();
			panelColliders = panelColliders.Where((SpringPanelCollider item) => item != null).ToArray();
			global::UnityEngine.Transform[] array = lengthLimitTargets;
			global::UnityEngine.Transform[] array2;
			if (array != null)
			{
				array2 = array.Where((global::UnityEngine.Transform target) => target != null).ToArray();
				if (array == null)
				{
					throw new global::System.NullReferenceException();
				}
			}
			else
			{
				array2 = new global::UnityEngine.Transform[0];
			}
			lengthLimitTargets = array2;
			InitializeSpringLengthAndTipPosition();
		}

		public global::UnityEngine.Vector3 ComputeChildPosition()
		{
			global::System.Collections.Generic.IList<global::UnityEngine.Transform> validChildren = GetValidChildren(localTransform);
			int count = validChildren.Count;
			float z;
			float y2;
			float x2;
			switch (count)
			{
			case 0:
			{
				global::UnityEngine.Vector3 position4 = localTransform.position;
				global::UnityEngine.Vector3 right = localTransform.right;
				float num24 = position4.x - right.x * 0.1f;
				float num25 = position4.y - right.y * 0.1f;
				z = position4.z - right.z * 0.1f;
				y2 = num25;
				x2 = num24;
				break;
			}
			default:
			{
				global::UnityEngine.Vector3 position2 = localTransform.position;
				float num13;
				float num14;
				float num15;
				float num16;
				if (count >= 1)
				{
					int num = 0;
					float num2 = 0f;
					float num3 = 0f;
					float num4 = 0f;
					float num5 = 0f;
					global::UnityEngine.Vector3 position3;
					while (true)
					{
						position3 = validChildren[num].position;
						if (num + 1 == count)
						{
							break;
						}
						int num6 = num + 1;
						float num7 = num2 + position3.z;
						float num8 = num3 + position3.x;
						float num9 = num4 + position3.y;
						num5 += (float)global::System.Math.Sqrt((position3.z - position2.z) * (position3.z - position2.z) + ((position3.x - position2.x) * (position3.x - position2.x) + (position3.y - position2.y) * (position3.y - position2.y)));
						num4 = num9;
						num3 = num8;
						num2 = num7;
						num = num6;
					}
					float num10 = num2 + position3.z;
					float num11 = num3 + position3.x;
					float num12 = num4 + position3.y;
					num13 = num5 + (float)global::System.Math.Sqrt((position3.z - position2.z) * (position3.z - position2.z) + ((position3.x - position2.x) * (position3.x - position2.x) + (position3.y - position2.y) * (position3.y - position2.y)));
					num14 = num12;
					num15 = num11;
					num16 = num10;
				}
				else
				{
					num16 = 0f;
					num15 = 0f;
					num14 = 0f;
					num13 = 0f;
				}
				float num19;
				float num20;
				float num21;
				if ((float)global::System.Math.Sqrt((num16 / (float)count - position2.z) * (num16 / (float)count - position2.z) + ((num15 / (float)count - position2.x) * (num15 / (float)count - position2.x) + (num14 / (float)count - position2.y) * (num14 / (float)count - position2.y))) > 1E-05f)
				{
					float num17 = (num15 / (float)count - position2.x) / (float)global::System.Math.Sqrt((num16 / (float)count - position2.z) * (num16 / (float)count - position2.z) + ((num15 / (float)count - position2.x) * (num15 / (float)count - position2.x) + (num14 / (float)count - position2.y) * (num14 / (float)count - position2.y)));
					float num18 = (num14 / (float)count - position2.y) / (float)global::System.Math.Sqrt((num16 / (float)count - position2.z) * (num16 / (float)count - position2.z) + ((num15 / (float)count - position2.x) * (num15 / (float)count - position2.x) + (num14 / (float)count - position2.y) * (num14 / (float)count - position2.y)));
					num19 = (num16 / (float)count - position2.z) / (float)global::System.Math.Sqrt((num16 / (float)count - position2.z) * (num16 / (float)count - position2.z) + ((num15 / (float)count - position2.x) * (num15 / (float)count - position2.x) + (num14 / (float)count - position2.y) * (num14 / (float)count - position2.y)));
					num20 = num18;
					num21 = num17;
				}
				else
				{
					num21 = global::UnityEngine.Vector3.zero.x;
					num20 = global::UnityEngine.Vector3.zero.y;
					num19 = global::UnityEngine.Vector3.zero.z;
				}
				float num22 = position2.x + num13 / (float)count * num21;
				float num23 = position2.y + num13 / (float)count * num20;
				z = position2.z + num13 / (float)count * num19;
				y2 = num23;
				x2 = num22;
				break;
			}
			case 1:
			{
				global::UnityEngine.Vector3 position = validChildren[0].position;
				float x = position.x;
				float y = position.y;
				z = position.z;
				y2 = y;
				x2 = x;
				break;
			}
			}
			return new global::UnityEngine.Vector3
			{
				x = x2,
				y = y2,
				z = z
			};
		}

		public void RemoveAllColliders()
		{
			sphereColliders = new SpringSphereCollider[0];
			capsuleColliders = new SpringCapsuleCollider[0];
			panelColliders = new SpringPanelCollider[0];
		}

		public void UpdateSpring(float deltaTime, global::UnityEngine.Vector3 externalForce)
		{
			// ReSekai: a step that covers ratio × the game's step (SpringManager.FollowFrameTime). The game's step is
			//   tip += force × dt²/2 + (tip - previous tip) × (1 - drag)
			// which, read as speed, is "keep (1 - drag) of the speed, add force × dt/2". Over ratio steps' worth of time
			// the speed kept is (1 - drag)^ratio, and the force adds dt/2 × (1 - kept) / drag: the exact result of the
			// game's rule under a steady force. Written back in the game's form: drag' = 1 - kept and
			// dt'² = dt² × ratio × (1 - kept) / drag. At ratio 1 nothing changes.
			float effectiveDrag = dragForce;
			float stepRatio = SpringManager.CurrentStepRatio;
			if (stepRatio != 1f)
			{
				float keptPerStep = global::UnityEngine.Mathf.Clamp01(1f - dragForce);
				if (keptPerStep > 0.9999f)
				{
					deltaTime *= stepRatio;
				}
				else
				{
					float kept = global::UnityEngine.Mathf.Pow(keptPerStep, stepRatio);
					deltaTime *= global::UnityEngine.Mathf.Sqrt(stepRatio * (1f - kept) / (1f - keptPerStep));
					effectiveDrag = 1f - kept;
				}
			}
			global::UnityEngine.Vector3 position = localTransform.position;
			global::UnityEngine.Quaternion localRotation = localTransform.localRotation;
			global::UnityEngine.Transform transform = parentTransform;
			skinAnimationLocalRotation = localRotation;
			global::UnityEngine.Quaternion rotation = transform.rotation;
			float x = initialLocalRotation.x;
			float y = initialLocalRotation.y;
			float z = initialLocalRotation.z;
			float w = initialLocalRotation.w;
			global::UnityEngine.Vector3 vector = boneAxis;
			global::UnityEngine.Vector3 vector2 = new global::UnityEngine.Quaternion
			{
				x = rotation.y * z + (rotation.w * x + rotation.x * w) - rotation.z * y,
				y = rotation.z * x + (rotation.w * y + rotation.y * w) - rotation.x * z,
				z = rotation.x * y + (rotation.w * z + rotation.z * w) - rotation.y * x,
				w = rotation.w * w - rotation.x * x - rotation.y * y - rotation.z * z
			} * vector;
			float num = springLength;
			float x2 = currTipPos.x;
			float y2 = currTipPos.y;
			float num2 = stiffnessForce;
			global::UnityEngine.Vector3 vector3 = currTipPos;
			float x3 = springForce.x;
			float y3 = springForce.y;
			float z2 = currTipPos.z;
			float z3 = springForce.z;
			float num3 = effectiveDrag;
			float x4 = prevTipPos.x;
			float y4 = prevTipPos.y;
			float z4 = prevTipPos.z;
			currTipPos = new global::UnityEngine.Vector3
			{
				x = x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)),
				y = y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)),
				z = z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4))
			};
			prevTipPos = vector3;
			float num6;
			float num7;
			float num8;
			if (!((float)global::System.Math.Sqrt((z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) * (z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) + ((x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) * (x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) + (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y) * (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y))) <= 0.001f))
			{
				float num4 = (x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) * (1f / (float)global::System.Math.Sqrt((z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) * (z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) + ((x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) * (x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) + (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y) * (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y))));
				float num5 = (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y) * (1f / (float)global::System.Math.Sqrt((z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) * (z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) + ((x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) * (x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) + (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y) * (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y))));
				num6 = (z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) * (1f / (float)global::System.Math.Sqrt((z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) * (z2 + (deltaTime * deltaTime * 0.5f * (z3 + (externalForce.z + num2 * (position.z + vector2.z * num - z2))) + (1f - num3) * (z2 - z4)) - position.z) + ((x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) * (x2 + ((x3 + (externalForce.x + (position.x + vector2.x * num - x2) * num2)) * (deltaTime * deltaTime * 0.5f) + (x2 - x4) * (1f - num3)) - position.x) + (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y) * (y2 + ((y3 + (externalForce.y + (position.y + vector2.y * num - y2) * num2)) * (deltaTime * deltaTime * 0.5f) + (y2 - y4) * (1f - num3)) - position.y))));
				num7 = num5;
				num8 = num4;
			}
			else
			{
				global::UnityEngine.Vector3 vector4 = localTransform.TransformDirection(boneAxis);
				float x5 = vector4.x;
				float y5 = vector4.y;
				num6 = vector4.z;
				num7 = y5;
				num8 = x5;
			}
			float num9 = springLength;
			currTipPos = new global::UnityEngine.Vector3
			{
				x = position.x + num8 * num9,
				y = position.y + num7 * num9,
				z = position.z + num6 * num9
			};
		}

		public void SatisfyConstraintsAndComputeRotation(float deltaTime, float dynamicRatio)
		{
			global::UnityEngine.Vector3 position = localTransform.position;
			SpringManager springManager = manager;
			cachedPosition = position;
			if (springManager.enableLengthLimits)
			{
				global::UnityEngine.Vector3 vector = ApplyLengthLimits(deltaTime);
				springManager = manager;
				currTipPos = vector;
			}
			int num;
			if (springManager.collideWithGround)
			{
				bool flag = CheckForGroundCollision();
				springManager = manager;
				num = ((!flag) ? 1 : 0) & 1;
			}
			else
			{
				num = 1;
			}
			if ((num & (springManager.enableCollision ? 1 : 0)) != 0)
			{
				bool flag2 = CheckForCollision();
				springManager = manager;
			}
			if (springManager.enableAngleLimits)
			{
				ApplyAngleLimits(deltaTime);
			}
			float num2 = currTipPos.x;
			float num3;
			float num4;
			if ((uint)(global::System.BitConverter.SingleToInt32Bits(num2) & 0x7FFFFFFF) <= 2139095040u)
			{
				num3 = currTipPos.y;
				if ((uint)(global::System.BitConverter.SingleToInt32Bits(num3) & 0x7FFFFFFF) <= 2139095040u)
				{
					num4 = currTipPos.z;
					if ((uint)(global::System.BitConverter.SingleToInt32Bits(num4) & 0x7FFFFFFF) < 2139095041u)
					{
						goto IL_04e4;
					}
				}
			}
			global::UnityEngine.Quaternion rotation = parentTransform.rotation;
			float x = initialLocalRotation.x;
			float y = initialLocalRotation.y;
			float z = initialLocalRotation.z;
			float w = initialLocalRotation.w;
			float x2 = cachedPosition.x;
			float y2 = cachedPosition.y;
			global::UnityEngine.Vector3 vector2 = boneAxis;
			float z2 = cachedPosition.z;
			global::UnityEngine.Vector3 vector3 = new global::UnityEngine.Quaternion
			{
				x = rotation.y * z + (rotation.w * x + rotation.x * w) - rotation.z * y,
				y = rotation.z * x + (rotation.w * y + rotation.y * w) - rotation.x * z,
				z = rotation.x * y + (rotation.w * z + rotation.z * w) - rotation.y * x,
				w = rotation.w * w - rotation.x * x - rotation.y * y - rotation.z * z
			} * vector2;
			float num5 = springLength;
			currTipPos = new global::UnityEngine.Vector3
			{
				x = x2 + vector3.x * num5,
				y = y2 + vector3.y * num5,
				z = z2 + vector3.z * num5
			};
			prevTipPos = currTipPos;
			float num6 = x2 + vector3.x * num5;
			float num7 = y2 + vector3.y * num5;
			num4 = z2 + vector3.z * num5;
			num3 = num7;
			num2 = num6;
			IL_04e4:
			global::UnityEngine.Quaternion b = ComputeRotation(new global::UnityEngine.Vector3
			{
				x = num2,
				y = num3,
				z = num4
			});
			global::UnityEngine.Quaternion a = skinAnimationLocalRotation;
			global::UnityEngine.Transform transform = localTransform;
			actualLocalRotation = b;
			transform.localRotation = global::UnityEngine.Quaternion.Lerp(a, b, dynamicRatio);
		}

		public void ComputeRotation(float dynamicRatio)
		{
			float num = currTipPos.x;
			float num2;
			float num3;
			if ((uint)(global::System.BitConverter.SingleToInt32Bits(num) & 0x7FFFFFFF) <= 2139095040u)
			{
				num2 = currTipPos.y;
				if ((uint)(global::System.BitConverter.SingleToInt32Bits(num2) & 0x7FFFFFFF) <= 2139095040u)
				{
					num3 = currTipPos.z;
					if ((uint)(global::System.BitConverter.SingleToInt32Bits(num3) & 0x7FFFFFFF) < 2139095041u)
					{
						goto IL_0370;
					}
				}
			}
			global::UnityEngine.Quaternion rotation = parentTransform.rotation;
			global::UnityEngine.Transform transform = localTransform;
			float z = initialLocalRotation.z;
			float w = initialLocalRotation.w;
			float x = initialLocalRotation.x;
			float y = initialLocalRotation.y;
			global::UnityEngine.Vector3 position = transform.position;
			global::UnityEngine.Vector3 vector = boneAxis;
			global::UnityEngine.Vector3 vector2 = new global::UnityEngine.Quaternion
			{
				x = rotation.y * z + (rotation.w * x + rotation.x * w) - rotation.z * y,
				y = rotation.z * x + (rotation.w * y + rotation.y * w) - rotation.x * z,
				z = rotation.x * y + (rotation.w * z + rotation.z * w) - rotation.y * x,
				w = rotation.w * w - rotation.x * x - rotation.y * y - rotation.z * z
			} * vector;
			float num4 = springLength;
			currTipPos = new global::UnityEngine.Vector3
			{
				x = position.x + vector2.x * num4,
				y = position.y + vector2.y * num4,
				z = position.z + vector2.z * num4
			};
			prevTipPos = currTipPos;
			float num5 = position.x + vector2.x * num4;
			float num6 = position.y + vector2.y * num4;
			num3 = position.z + vector2.z * num4;
			num2 = num6;
			num = num5;
			IL_0370:
			global::UnityEngine.Quaternion b = ComputeRotation(new global::UnityEngine.Vector3
			{
				x = num,
				y = num2,
				z = num3
			});
			global::UnityEngine.Quaternion a = skinAnimationLocalRotation;
			global::UnityEngine.Transform transform2 = localTransform;
			actualLocalRotation = b;
			transform2.localRotation = global::UnityEngine.Quaternion.Lerp(a, b, dynamicRatio);
		}

		public global::UnityEngine.Transform GetPivotTransform()
		{
			if (!hasPivotNode)
			{
				if (pivotNode == null)
				{
					global::UnityEngine.Transform transform = parentTransform;
					if (transform is null)
					{
						transform = localTransform;
					}
					pivotNode = transform;
				}
				hasPivotNode = true;
			}
			return pivotNode;
		}

		private static global::System.Collections.Generic.IList<global::UnityEngine.Transform> GetValidChildren(global::UnityEngine.Transform parent)
		{
			int childCount = parent.childCount;
			global::System.Collections.Generic.List<global::UnityEngine.Transform> list = new global::System.Collections.Generic.List<global::UnityEngine.Transform>(childCount);
			if (childCount >= 1)
			{
				int num = 0;
				while (true)
				{
					global::UnityEngine.Transform child = parent.GetChild(num);
					if (child.GetComponent<SpringBonePivot>() == null)
					{
						list.Add(child);
					}
					if (childCount == num + 1)
					{
						break;
					}
					num++;
				}
				return list;
			}
			return list;
		}

		private void ApplyAngleLimits(float deltaTime)
		{
			if ((yAngleLimits.active || zAngleLimits.active) && (hasPivotNode || !(pivotNode == null)))
			{
				float x = currTipPos.x;
				float y = currTipPos.y;
				float z = currTipPos.z;
				float x2 = cachedPosition.x;
				float y2 = cachedPosition.y;
				float z2 = cachedPosition.z;
				global::UnityEngine.Quaternion rotation = GetPivotTransform().rotation;
				global::CP.QuaternionUtility.Left(rotation, ref angleForward);
				global::CP.QuaternionUtility.Back(rotation, ref angleBack);
				global::CP.QuaternionUtility.Down(rotation, ref angleDown);
				AngleLimits angleLimits = yAngleLimits;
				global::UnityEngine.Vector3 vector;
				if (!angleLimits.active)
				{
					vector = new global::UnityEngine.Vector3
					{
						x = x - x2,
						y = y - y2,
						z = z - z2
					};
				}
				else
				{
					global::UnityEngine.Vector3 basisSide = angleDown;
					global::UnityEngine.Vector3 basisUp = angleBack;
					global::UnityEngine.Vector3 basisForward = angleForward;
					float springStrength = angularStiffness;
					vector = new global::UnityEngine.Vector3
					{
						x = x - x2,
						y = y - y2,
						z = z - z2
					};
					bool flag = angleLimits.ConstrainVector(basisSide, basisUp, basisForward, springStrength, deltaTime, ref vector);
				}
				AngleLimits angleLimits2 = zAngleLimits;
				if (angleLimits2.active)
				{
					bool flag2 = angleLimits2.ConstrainVector(angleBack, angleDown, angleForward, angularStiffness, deltaTime, ref vector);
				}
				currTipPos = new global::UnityEngine.Vector3
				{
					x = x2 + vector.x,
					y = y2 + vector.y,
					z = z2 + vector.z
				};
			}
		}

		private bool CheckForCollision()
		{
			global::UnityEngine.Transform transform = localTransform;
			if (transform is null)
			{
				throw new global::System.NullReferenceException();
			}
			float x = radius;
			float x2 = currTipPos.x;
			float y = currTipPos.y;
			float z = currTipPos.z;
			global::UnityEngine.Vector3 vector = cachedPosition;
			global::UnityEngine.Vector3 vector2 = transform.TransformDirection(x, 0f, 0f);
			SpringCapsuleCollider[] array = capsuleColliders;
			global::UnityEngine.Vector3 vector3 = new global::UnityEngine.Vector3
			{
				z = 1f
			};
			bool flag = false;
			global::UnityEngine.Vector3 hitNormal = vector3;
			long num = 0L;
			int num2 = 0;
			while (num2 < array.Length)
			{
				SpringCapsuleCollider springCapsuleCollider = array[(nint)num];
				if (springCapsuleCollider.enabled)
				{
					CollisionStatus collisionStatus = springCapsuleCollider.CheckForCollisionAndReact(vector, ref currTipPos, (float)global::System.Math.Sqrt(vector2.z * vector2.z + (vector2.x * vector2.x + vector2.y * vector2.y)), ref hitNormal);
					flag = flag || collisionStatus != CollisionStatus.NoCollision;
				}
				array = capsuleColliders;
				num2++;
				num++;
			}
			SpringSphereCollider[] array2 = sphereColliders;
			int num3 = 0;
			long num4 = 0L;
			while (num3 < array2.Length)
			{
				SpringSphereCollider springSphereCollider = array2[(nint)num4];
				if (springSphereCollider.enabled)
				{
					CollisionStatus collisionStatus2 = springSphereCollider.CheckForCollisionAndReact(vector, ref currTipPos, (float)global::System.Math.Sqrt(vector2.z * vector2.z + (vector2.x * vector2.x + vector2.y * vector2.y)), ref hitNormal);
					flag = flag || collisionStatus2 != CollisionStatus.NoCollision;
				}
				array2 = sphereColliders;
				num3++;
				num4++;
			}
			SpringPanelCollider[] array3 = panelColliders;
			int num5 = array3.Length;
			if (num5 >= 1)
			{
				long num6 = 0L;
				int num7 = 0;
				while (true)
				{
					SpringPanelCollider springPanelCollider = array3[(nint)num6];
					if (springPanelCollider.enabled)
					{
						CollisionStatus collisionStatus3 = springPanelCollider.CheckForCollisionAndReact(vector, springLength, ref currTipPos, (float)global::System.Math.Sqrt(vector2.z * vector2.z + (vector2.x * vector2.x + vector2.y * vector2.y)), ref hitNormal);
						flag = flag || collisionStatus3 != CollisionStatus.NoCollision;
					}
					if (num5 == num7 + 1)
					{
						break;
					}
					array3 = panelColliders;
					num6 = (uint)(num7 + 1);
					num7++;
				}
			}
			if (flag)
			{
				SpringManager springManager = manager;
				if (springManager is null)
				{
					throw new global::System.NullReferenceException();
				}
				float x3 = prevTipPos.x;
				float y2 = prevTipPos.y;
				float z2 = prevTipPos.z;
				float bounce = springManager.bounce;
				float friction = springManager.friction;
				if ((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction))) > 0.0001f)
				{
					float x4 = currTipPos.x;
					float y3 = currTipPos.y;
					float z3 = currTipPos.z;
					float x5 = currTipPos.x;
					float y4 = currTipPos.y;
					float z4 = currTipPos.z;
					prevTipPos = new global::UnityEngine.Vector3
					{
						x = x5 - (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)),
						y = y4 - (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)),
						z = z4 - (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction))
					};
					float num10;
					float num11;
					float num12;
					if ((float)global::System.Math.Sqrt((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)))) > 1E-05f)
					{
						float num8 = (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) / (float)global::System.Math.Sqrt((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction))));
						float num9 = (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) / (float)global::System.Math.Sqrt((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction))));
						num10 = (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) / (float)global::System.Math.Sqrt((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction))));
						num11 = num9;
						num12 = num8;
					}
					else
					{
						num12 = global::UnityEngine.Vector3.zero.x;
						num11 = global::UnityEngine.Vector3.zero.y;
						num10 = global::UnityEngine.Vector3.zero.z;
					}
					global::UnityEngine.Vector3 vector4 = default;
					float num13 = num12;
					float num14 = (float)global::System.Math.Sqrt((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)))) - (float)global::System.Math.Sqrt((x4 - x3) * (x4 - x3) + (y3 - y2) * (y3 - y2) + (z3 - z2) * (z3 - z2));
					float num15 = 0f;
					float num16 = num14;
					uint num17 = (uint)global::System.BitConverter.SingleToInt32Bits(num16);
					uint num18 = (uint)global::System.BitConverter.SingleToInt32Bits(num15);
					vector4.x = x5 + num13 * ((num16 == num15) ? global::System.BitConverter.Int32BitsToSingle((int)(num17 & num18)) : (((num17 & 0x7FFFFFFF) > 2139095040 && (num17 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num17 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040 && (num18 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : (((num17 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num17 | 0x400000)) : (((num18 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num18 | 0x400000)) : ((!(num16 > num15)) ? num15 : num16))))));
					float num19 = num11;
					float num20 = (float)global::System.Math.Sqrt((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)))) - (float)global::System.Math.Sqrt((x4 - x3) * (x4 - x3) + (y3 - y2) * (y3 - y2) + (z3 - z2) * (z3 - z2));
					float num21 = 0f;
					float num22 = num20;
					uint num23 = (uint)global::System.BitConverter.SingleToInt32Bits(num22);
					uint num24 = (uint)global::System.BitConverter.SingleToInt32Bits(num21);
					vector4.y = y4 + num19 * ((num22 == num21) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 & num24)) : (((num23 & 0x7FFFFFFF) > 2139095040 && (num23 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : (((num24 & 0x7FFFFFFF) > 2139095040 && (num24 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : (((num23 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num23 | 0x400000)) : (((num24 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num24 | 0x400000)) : ((!(num22 > num21)) ? num21 : num22))))));
					float num25 = (float)global::System.Math.Sqrt((hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.z * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + ((hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.x * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) + (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)) * (hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)))) * bounce + (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f) - hitNormal.y * (hitNormal.z * (z - z2 + hitNormal.z * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + (hitNormal.x * (x2 - x3 + hitNormal.x * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f)) + hitNormal.y * (y - y2 + hitNormal.y * (((z - z2) * hitNormal.z + ((x2 - x3) * hitNormal.x + (y - y2) * hitNormal.y)) * -2f))))) * (1f - friction)))) - (float)global::System.Math.Sqrt((x4 - x3) * (x4 - x3) + (y3 - y2) * (y3 - y2) + (z3 - z2) * (z3 - z2));
					float num26 = 0f;
					float num27 = num25;
					uint num28 = (uint)global::System.BitConverter.SingleToInt32Bits(num27);
					uint num29 = (uint)global::System.BitConverter.SingleToInt32Bits(num26);
					vector4.z = z4 + ((num27 == num26) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 & num29)) : (((num28 & 0x7FFFFFFF) > 2139095040 && (num28 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : (((num29 & 0x7FFFFFFF) > 2139095040 && (num29 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num29 | 0x400000)) : (((num28 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num28 | 0x400000)) : (((num29 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num29 | 0x400000)) : ((!(num27 > num26)) ? num26 : num27)))))) * num10;
					currTipPos = vector4;
				}
				else
				{
					prevTipPos = currTipPos;
				}
			}
			return flag;
		}

		private bool CheckForGroundCollision()
		{
			float x = currTipPos.x;
			float y = currTipPos.y;
			float z = currTipPos.z;
			float x2 = cachedPosition.x;
			float y2 = cachedPosition.y;
			float z2 = cachedPosition.z;
			global::UnityEngine.Vector3 vector = localTransform.TransformDirection(radius, 0f, 0f);
			float x3 = currTipPos.x;
			float y3 = currTipPos.y;
			float z3 = currTipPos.z;
			float groundHeight = manager.groundHeight;
			global::UnityEngine.Vector3 localTailPosition = new global::UnityEngine.Vector3
			{
				x = x,
				y = y - groundHeight,
				z = z
			};
			CollisionStatus collisionStatus = SpringPanelCollider.CheckForCollisionWithAlignedPlaneAndReact(new global::UnityEngine.Vector3
			{
				x = x2,
				y = y2 - groundHeight,
				z = z2
			}, (float)global::System.Math.Sqrt((x3 - x2) * (x3 - x2) + (y3 - y2) * (y3 - y2) + (z3 - z2) * (z3 - z2)), ref localTailPosition, (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y)), SpringPanelCollider.Axis.Y);
			if (collisionStatus != CollisionStatus.NoCollision)
			{
				float num = springLength;
				currTipPos = FixBoneLength(cachedPosition, new global::UnityEngine.Vector3
				{
					x = localTailPosition.x,
					y = groundHeight + localTailPosition.y,
					z = localTailPosition.z
				}, num * 0.5f, num);
				prevTipPos = currTipPos;
			}
			return collisionStatus != CollisionStatus.NoCollision;
		}

		private global::UnityEngine.Vector3 FixBoneLength(global::UnityEngine.Vector3 headPosition, global::UnityEngine.Vector3 tailPosition, float minLength, float maxLength)
		{
			float num3;
			float num4;
			float num5;
			if (!((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))) <= 0.001f))
			{
				float num = (tailPosition.x - headPosition.x) * (((((!((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))) < minLength)) ? ((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y)))) : minLength) > maxLength) ? maxLength : ((!((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))) < minLength)) ? ((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y)))) : minLength)) / (float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))));
				float num2 = (tailPosition.y - headPosition.y) * (((((!((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))) < minLength)) ? ((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y)))) : minLength) > maxLength) ? maxLength : ((!((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))) < minLength)) ? ((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y)))) : minLength)) / (float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))));
				num3 = (tailPosition.z - headPosition.z) * (((((!((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))) < minLength)) ? ((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y)))) : minLength) > maxLength) ? maxLength : ((!((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))) < minLength)) ? ((float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y)))) : minLength)) / (float)global::System.Math.Sqrt((tailPosition.z - headPosition.z) * (tailPosition.z - headPosition.z) + ((tailPosition.x - headPosition.x) * (tailPosition.x - headPosition.x) + (tailPosition.y - headPosition.y) * (tailPosition.y - headPosition.y))));
				num4 = num2;
				num5 = num;
			}
			else
			{
				global::UnityEngine.Vector3 vector = localTransform.TransformDirection(boneAxis);
				float num6 = vector.x * minLength;
				float num7 = vector.y * minLength;
				num3 = vector.z * minLength;
				num4 = num7;
				num5 = num6;
			}
			return new global::UnityEngine.Vector3
			{
				x = headPosition.x + num5,
				y = headPosition.y + num4,
				z = headPosition.z + num3
			};
		}

		private void InitializeSpringLengthAndTipPosition()
		{
			global::UnityEngine.Vector3 vector = ComputeChildPosition();
			global::UnityEngine.Vector3 position = localTransform.position;
			global::UnityEngine.Transform[] array = lengthLimitTargets;
			currTipPos = vector;
			prevTipPos.x = vector.x;
			springLength = (float)global::System.Math.Sqrt((position.z - vector.z) * (position.z - vector.z) + ((position.x - vector.x) * (position.x - vector.x) + (position.y - vector.y) * (position.y - vector.y)));
			prevTipPos.y = vector.y;
			prevTipPos.z = vector.z;
			int num = array.Length;
			lengthsToLimitTargets = new float[num];
			if (num >= 1)
			{
				long num2 = 0L;
				int num3 = 0;
				while (true)
				{
					global::UnityEngine.Transform transform = lengthLimitTargets[(nint)num2];
					float[] array2 = lengthsToLimitTargets;
					global::UnityEngine.Vector3 position2 = transform.position;
					array2[(nint)num2] = (float)global::System.Math.Sqrt((position2.z - vector.z) * (position2.z - vector.z) + ((position2.x - vector.x) * (position2.x - vector.x) + (position2.y - vector.y) * (position2.y - vector.y)));
					if (num == num3 + 1)
					{
						break;
					}
					num2 = (uint)(num3 + 1);
					num3++;
				}
				appliedLengthScale = 1f;
			}
			else
			{
				appliedLengthScale = 1f;
			}
		}

		private global::UnityEngine.Quaternion ComputeRotation(global::UnityEngine.Vector3 tipPosition)
		{
			global::UnityEngine.Vector3 position = localTransform.position;
			global::UnityEngine.Quaternion rotation = parentTransform.rotation;
			float x = initialLocalRotation.x;
			float y = initialLocalRotation.y;
			float z = initialLocalRotation.z;
			float w = initialLocalRotation.w;
			global::UnityEngine.Vector3 vector = global::UnityEngine.Quaternion.Inverse(new global::UnityEngine.Quaternion
			{
				x = rotation.y * z + (rotation.w * x + rotation.x * w) - rotation.z * y,
				y = rotation.z * x + (rotation.w * y + rotation.y * w) - rotation.x * z,
				z = rotation.x * y + (rotation.w * z + rotation.z * w) - rotation.y * x,
				w = rotation.w * w - rotation.x * x - rotation.y * y - rotation.z * z
			}) * new global::UnityEngine.Vector3
			{
				x = tipPosition.x - position.x,
				y = tipPosition.y - position.y,
				z = tipPosition.z - position.z
			};
			global::UnityEngine.Quaternion quaternion = global::UnityEngine.Quaternion.FromToRotation(boneAxis, new global::UnityEngine.Vector3
			{
				x = vector.x / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y)),
				y = vector.y / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y)),
				z = vector.z / (float)global::System.Math.Sqrt(vector.z * vector.z + (vector.x * vector.x + vector.y * vector.y))
			});
			float z2 = initialLocalRotation.z;
			float w2 = initialLocalRotation.w;
			float x2 = initialLocalRotation.x;
			float y2 = initialLocalRotation.y;
			return new global::UnityEngine.Quaternion
			{
				x = quaternion.z * y2 + (x2 * quaternion.w + quaternion.x * w2) - quaternion.y * z2,
				y = quaternion.x * z2 + (quaternion.w * y2 + quaternion.y * w2) - x2 * quaternion.z,
				z = x2 * quaternion.y + (quaternion.w * z2 + quaternion.z * w2) - quaternion.x * y2,
				w = quaternion.w * w2 - x2 * quaternion.x - quaternion.y * y2 - quaternion.z * z2
			};
		}

		private global::UnityEngine.Vector3 ApplyLengthLimits(float deltaTime)
		{
			global::UnityEngine.Transform[] array = lengthLimitTargets;
			int num = array.Length;
			float x4;
			float y4;
			float z4;
			if (num != 0)
			{
				float springConstant = SpringConstant;
				movement = default;
				float num7;
				float num8;
				float num9;
				if (num >= 1)
				{
					long num2 = 0L;
					int num3 = 0;
					global::UnityEngine.Vector3 position;
					float x;
					float y;
					float num4;
					float z;
					float x2;
					float y2;
					float z2;
					while (true)
					{
						position = array[(nint)num2].position;
						float[] array2 = lengthsToLimitTargets;
						x = currTipPos.x;
						y = currTipPos.y;
						num4 = array2[(nint)num2];
						z = currTipPos.z;
						x2 = movement.x;
						y2 = movement.y;
						z2 = movement.z;
						movement = new global::UnityEngine.Vector3
						{
							x = x2 - (x - position.x) * (1f / (float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z))) * (springConstant * deltaTime * deltaTime * ((float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z)) - num4)),
							y = y2 - (y - position.y) * (1f / (float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z))) * (springConstant * deltaTime * deltaTime * ((float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z)) - num4)),
							z = z2 - (z - position.z) * (1f / (float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z))) * (springConstant * deltaTime * deltaTime * ((float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z)) - num4))
						};
						if (num == num3 + 1)
						{
							break;
						}
						array = lengthLimitTargets;
						num2 = (uint)(num3 + 1);
						num3++;
					}
					float num5 = x2 - (x - position.x) * (1f / (float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z))) * (springConstant * deltaTime * deltaTime * ((float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z)) - num4));
					float num6 = y2 - (y - position.y) * (1f / (float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z))) * (springConstant * deltaTime * deltaTime * ((float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z)) - num4));
					num7 = z2 - (z - position.z) * (1f / (float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z))) * (springConstant * deltaTime * deltaTime * ((float)global::System.Math.Sqrt((x - position.x) * (x - position.x) + (y - position.y) * (y - position.y) + (z - position.z) * (z - position.z)) - num4));
					num8 = num6;
					num9 = num5;
				}
				else
				{
					num9 = 0f;
					num8 = 0f;
					num7 = 0f;
				}
				float x3 = currTipPos.x;
				float y3 = currTipPos.y;
				float z3 = currTipPos.z;
				x4 = x3 + num9;
				y4 = y3 + num8;
				z4 = z3 + num7;
			}
			else
			{
				x4 = currTipPos.x;
				y4 = currTipPos.y;
				z4 = currTipPos.z;
			}
			return new global::UnityEngine.Vector3
			{
				x = x4,
				y = y4,
				z = z4
			};
		}

		public void SetSpringLengthScale(float scale)
		{
			if (!(localTransform == null))
			{
				if (parentTransform == null)
				{
					global::UnityEngine.Debug.LogWarning("[SpringBone] SetSpringLengthScale: 初期化前のため適用できませんでした。SpringBone=\"" + name + "\"");
					return;
				}
				float num = appliedLengthScale;
				float epsilon = global::UnityEngine.Mathf.Epsilon;
				float epsilon2 = global::UnityEngine.Mathf.Epsilon;
				float num2 = global::System.Math.Abs(1f - scale / ((!(num > epsilon)) ? epsilon : num));
				float num3 = global::System.Math.Abs(scale / ((!(num > epsilon)) ? epsilon : num));
				float num4 = 1f;
				float num5 = num3;
				uint num6 = (uint)global::System.BitConverter.SingleToInt32Bits(num5);
				uint num7 = (uint)global::System.BitConverter.SingleToInt32Bits(num4);
				float num13;
				if (((num5 == num4) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 & num7)) : (((num6 & 0x7FFFFFFF) > 2139095040 && (num6 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : (((num7 & 0x7FFFFFFF) > 2139095040 && (num7 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num7 | 0x400000)) : (((num6 & 0x7FFFFFFF) > 2139095040) ? (((num7 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num7)) : (((num7 & 0x7FFFFFFF) > 2139095040) ? (((num6 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num7 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num6)) : ((!(num5 > num4)) ? num4 : num5)))))) * 1E-06f > epsilon2 * 8f)
				{
					float num8 = global::System.Math.Abs(scale / ((!(num > epsilon)) ? epsilon : num));
					float num9 = 1f;
					float num10 = num8;
					uint num11 = (uint)global::System.BitConverter.SingleToInt32Bits(num10);
					uint num12 = (uint)global::System.BitConverter.SingleToInt32Bits(num9);
					num13 = ((num10 == num9) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 & num12)) : (((num11 & 0x7FFFFFFF) > 2139095040 && (num11 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : (((num12 & 0x7FFFFFFF) > 2139095040 && (num12 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num12 | 0x400000)) : (((num11 & 0x7FFFFFFF) > 2139095040) ? (((num12 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num12)) : (((num12 & 0x7FFFFFFF) > 2139095040) ? (((num11 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num12 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num11)) : ((!(num10 > num9)) ? num9 : num10)))))) * 1E-06f;
				}
				else
				{
					num13 = epsilon2 * 8f;
				}
				if (num2 < num13)
				{
					return;
				}
				float num14 = springLength;
				global::UnityEngine.Transform transform = localTransform;
				appliedLengthScale = scale;
				springLength = scale / ((!(num > epsilon)) ? epsilon : num) * num14;
				global::UnityEngine.Vector3 position = transform.position;
				global::UnityEngine.Quaternion rotation = parentTransform.rotation;
				float x = initialLocalRotation.x;
				float y = initialLocalRotation.y;
				float z = initialLocalRotation.z;
				float w = initialLocalRotation.w;
				global::UnityEngine.Vector3 vector = boneAxis;
				global::UnityEngine.Vector3 vector2 = new global::UnityEngine.Quaternion
				{
					x = rotation.y * z + (rotation.w * x + rotation.x * w) - rotation.z * y,
					y = rotation.z * x + (rotation.w * y + rotation.y * w) - rotation.x * z,
					z = rotation.x * y + (rotation.w * z + rotation.z * w) - rotation.y * x,
					w = rotation.w * w - rotation.x * x - rotation.y * y - rotation.z * z
				} * vector;
				float num15 = springLength;
				float[] array = lengthsToLimitTargets;
				currTipPos = new global::UnityEngine.Vector3
				{
					x = position.x + vector2.x * num15,
					y = position.y + vector2.y * num15,
					z = position.z + vector2.z * num15
				};
				prevTipPos = currTipPos;
				if (array == null)
				{
					return;
				}
				int num16 = array.Length;
				if (num16 < 1)
				{
					return;
				}
				long num17 = 0L;
				while (true)
				{
					float num18 = array[(nint)num17];
					array[(nint)num17] = scale / ((!(num > epsilon)) ? epsilon : num) * num18;
					if (num17 + 1L >= num16)
					{
						break;
					}
					num17++;
				}
			}
			else
			{
				global::UnityEngine.Debug.LogWarning("[SpringBone] SetSpringLengthScale: 初期化前のため適用できませんでした。SpringBone=\"" + name + "\"");
			}
		}

		public SpringBone()
		{
			springForce.x = 0f;
			springForce.y = -0.0001f;
			springForce.z = 0f;
			windInfluence = 1f;
			angularStiffness = 100f;
			yAngleLimits = new AngleLimits();
			zAngleLimits = new AngleLimits();
			boneAxis.z = 0f;
			radius = 0.05f;
			boneAxis.x = -1f;
			boneAxis.y = 0f;
			appliedLengthScale = 1f;
		}
	}
}
