using System;
using System.Collections.Generic;
using System.Linq;
using Sekai.Core.Live;
using Sekai.Extensions;
using Sekai.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sekai.Core
{
	[global::UnityEngine.ExecuteInEditMode]
	public class MusicItemModel : global::UnityEngine.MonoBehaviour, global::Sekai.Rendering.ISekaiMusicItem
	{
		private class MusicItemMaterialData
		{
			public global::UnityEngine.Material opaqueMaterial;

			public global::UnityEngine.Material transparentMaterial;
		}

		private readonly string OpaqueShaderName = "Sekai/Live/Character/Toon";

		private readonly string TransparentShaderName = "Sekai/Live/MusicItem/Toon";

		private readonly string ErrorShaderName = "Hidden/InternalErrorShader";

		/// <summary>ReSekai: the stand-in for the missing opaque shader is logged once a run.</summary>
		private static bool reSekaiShaderLogged;

		private readonly int CharacterId = global::UnityEngine.Shader.PropertyToID("_CharacterId");

		private readonly int TransparencyId = global::UnityEngine.Shader.PropertyToID("_Transparency");

		private readonly int CharacterReflectionOffId = global::UnityEngine.Shader.PropertyToID("_CharacterReflectionOff");

		private readonly string PositionNodeName = "Position";

		private global::UnityEngine.Transform positionNode;

		private global::UnityEngine.Vector3 originalPositionScale;

		private bool isScaleOverridden;

		private readonly string[] AllowedNonDefaultShaderNames = new string[1] { "Sekai/Live/Stage/LightMap" };

		private global::UnityEngine.Shader errorShader;

		[global::UnityEngine.SerializeField]
		[global::UnityEngine.RangeAttribute(0f, 1f)]
		private float opacity = 1f;

		[global::UnityEngine.HideInInspector]
		[global::UnityEngine.SerializeField]
		private int formationId;

		private bool isPrevOpaque;

		private bool isPrevHiding;

		private float prevTransparency;

		private global::UnityEngine.Renderer[] renderers;

		private global::System.Collections.Generic.Dictionary<global::UnityEngine.Renderer, global::Sekai.Core.MusicItemModel.MusicItemMaterialData> materialDict;

		private bool useNonDefaultShader;

		public int FormationId
		{
			get
			{
				return formationId;
			}
			set
			{
				formationId = value;
				UpdateFormationId();
			}
		}

		public bool IsHiding { get; private set; }

		public bool IsOpaque { get; private set; }

		public bool MeshVisible { get; private set; } = true;

		[global::UnityEngine.SerializeField]
		private global::UnityEngine.Vector2 uvScale = global::UnityEngine.Vector2.one;

		[global::UnityEngine.SerializeField]
		private global::UnityEngine.Vector2 uvOffset = global::UnityEngine.Vector2.zero;

		private global::UnityEngine.Vector2 prevUvScale = global::UnityEngine.Vector2.one;

		private global::UnityEngine.Vector2 prevUvOffset = global::UnityEngine.Vector2.zero;

		private void Start()
		{
			renderers = gameObject.GetComponentsInChildren<global::UnityEngine.Renderer>(includeInactive: true);
			if (useNonDefaultShader)
			{
				UpdateMaterialForNonDefaultShader(forceUpdate: true);
				return;
			}
			UpdateFormationId();
			UpdateMaterial(forceUpdate: true);
			UpdateReflection();
		}

		public void Setup(float height, float offset)
		{
			SetScaleAdjust(height);
			SetPositionAdjust(offset);
		}

		public void SetScaleAdjust(float height)
		{
			positionNode = base.transform.GetComponentsInChildren<global::UnityEngine.Transform>().First((global::UnityEngine.Transform transform2) => transform2.name == PositionNodeName);
			if (positionNode != null)
			{
				global::UnityEngine.Transform transform = positionNode;
				float y = global::UnityEngine.Vector3.one.y;
				float z = global::UnityEngine.Vector3.one.z;
				float x = global::UnityEngine.Vector3.one.x;
				transform.localScale = new global::UnityEngine.Vector3
				{
					x = x * height,
					y = y * height,
					z = z * height
				};
			}
		}

		public void SetPositionAdjust(float offset)
		{
			global::UnityEngine.Transform[] array = (from x in base.transform.GetComponentsInChildren<global::UnityEngine.Transform>()
				where x.name == "PositionOffset"
				select x).ToArray();
			int num = array.Length;
			if (num == 0 || num < 1)
			{
				return;
			}
			long num2 = 0L;
			int num3 = 0;
			while (true)
			{
				global::UnityEngine.Transform transform = array[(nint)num2];
				KeyboardAdjuster[] componentsInChildren = transform.GetComponentsInChildren<KeyboardAdjuster>();
				if (componentsInChildren.IsNullOrEmpty())
				{
					global::UnityEngine.Vector3 localPosition = transform.localPosition;
					transform.localPosition = new global::UnityEngine.Vector3
					{
						x = localPosition.x,
						y = offset,
						z = localPosition.z
					};
				}
				else if (componentsInChildren.Length >= 1)
				{
					long num4 = 0L;
					int num5 = 0;
					while (true)
					{
						componentsInChildren[(nint)num4].AdjustHeelOffset(offset);
						if (num5 + 1 >= componentsInChildren.Length)
						{
							break;
						}
						num4 = (uint)(num5 + 1);
						num5++;
					}
				}
				if (num3 + 1 >= array.Length)
				{
					break;
				}
				num2 = (uint)(num3 + 1);
				num3++;
			}
		}

		public void ApplyScaleOverride(float scale)
		{
			if (!(positionNode == null))
			{
				float x;
				if (isScaleOverridden)
				{
					x = originalPositionScale.x;
				}
				else
				{
					global::UnityEngine.Vector3 vector = (originalPositionScale = positionNode.localScale);
					isScaleOverridden = true;
					x = vector.x;
				}
				global::UnityEngine.Transform transform = positionNode;
				float y = originalPositionScale.y;
				float z = originalPositionScale.z;
				global::UnityEngine.Vector3 localScale = default;
				float num = x;
				float num2 = x;
				float num3 = 1.5f;
				float num4 = num2;
				uint num5 = (uint)global::System.BitConverter.SingleToInt32Bits(num4);
				uint num6 = (uint)global::System.BitConverter.SingleToInt32Bits(num3);
				localScale.x = num * (scale / ((num4 == num3) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 & num6)) : (((num5 & 0x7FFFFFFF) > 2139095040 && (num5 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : (((num6 & 0x7FFFFFFF) > 2139095040 && (num6 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : (((num5 & 0x7FFFFFFF) > 2139095040) ? (((num6 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num5 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num6)) : (((num6 & 0x7FFFFFFF) > 2139095040) ? (((num5 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num6 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num5)) : ((!(num4 > num3)) ? num3 : num4)))))));
				float num7 = x;
				float num8 = 1.5f;
				float num9 = num7;
				uint num10 = (uint)global::System.BitConverter.SingleToInt32Bits(num9);
				uint num11 = (uint)global::System.BitConverter.SingleToInt32Bits(num8);
				localScale.y = scale / ((num9 == num8) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 & num11)) : (((num10 & 0x7FFFFFFF) > 2139095040 && (num10 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : (((num11 & 0x7FFFFFFF) > 2139095040 && (num11 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : (((num10 & 0x7FFFFFFF) > 2139095040) ? (((num11 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num10 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num11)) : (((num11 & 0x7FFFFFFF) > 2139095040) ? (((num10 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num11 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num10)) : ((!(num9 > num8)) ? num8 : num9)))))) * y;
				float num12 = x;
				float num13 = 1.5f;
				float num14 = num12;
				uint num15 = (uint)global::System.BitConverter.SingleToInt32Bits(num14);
				uint num16 = (uint)global::System.BitConverter.SingleToInt32Bits(num13);
				localScale.z = scale / ((num14 == num13) ? global::System.BitConverter.Int32BitsToSingle((int)(num15 & num16)) : (((num15 & 0x7FFFFFFF) > 2139095040 && (num15 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num15 | 0x400000)) : (((num16 & 0x7FFFFFFF) > 2139095040 && (num16 & 0x400000) == 0) ? global::System.BitConverter.Int32BitsToSingle((int)(num16 | 0x400000)) : (((num15 & 0x7FFFFFFF) > 2139095040) ? (((num16 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num15 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num16)) : (((num16 & 0x7FFFFFFF) > 2139095040) ? (((num15 & 0x7FFFFFFF) > 2139095040) ? global::System.BitConverter.Int32BitsToSingle((int)(num16 | 0x400000)) : global::System.BitConverter.Int32BitsToSingle((int)num15)) : ((!(num14 > num13)) ? num13 : num14)))))) * z;
				transform.localScale = localScale;
			}
		}

		public void RestoreScaleOverride()
		{
			if (isScaleOverridden)
			{
				if (positionNode != null)
				{
					positionNode.localScale = originalPositionScale;
				}
				isScaleOverridden = false;
			}
		}

		private void UpdateFormationId()
		{
			if (useNonDefaultShader)
			{
				return;
			}
			renderers = gameObject.GetComponentsInChildren<global::UnityEngine.Renderer>(includeInactive: true);
			global::UnityEngine.Renderer[] array = renderers;
			int num = 0;
			long num2 = 0L;
			while (num < array.Length)
			{
				global::UnityEngine.Material[] sharedMaterials = array[(nint)num2].sharedMaterials;
				if (sharedMaterials.Length >= 1)
				{
					long num3 = 0L;
					int num4 = 0;
					while (true)
					{
						sharedMaterials[(nint)num3].SetInt(CharacterId, formationId);
						if (num4 + 1 >= sharedMaterials.Length)
						{
							break;
						}
						num3 = (uint)(num4 + 1);
						num4++;
					}
				}
				array = renderers;
				num2 = (uint)(num + 1);
				num++;
			}
		}

		private void UpdateMaterial(bool forceUpdate = false)
		{
			SetupMaterialData();
			global::UnityEngine.Renderer[] array = renderers;
			if (array == null)
			{
				return;
			}
			int num6;
			int num9;
			bool flag7;
			global::UnityEngine.Renderer[] array3;
			int num10;
			long num11;
			global::System.Action<global::UnityEngine.Renderer, int> action;
			if (MeshVisible)
			{
				float num = opacity;
				bool flag = IsHiding;
				bool flag2 = IsOpaque;
				isPrevHiding = flag;
				isPrevOpaque = flag2;
				bool flag3;
				if (!(num <= 0f))
				{
					IsHiding = false;
					flag3 = !(num < 1f);
				}
				else
				{
					IsHiding = true;
					flag3 = false;
				}
				IsOpaque = flag3;
				if (!(num <= 0f))
				{
					array.ForEach((global::UnityEngine.Renderer r, int _) =>
					{
						r.enabled = true;
					});
					bool flag4 = IsOpaque;
					int num2;
					if (isPrevOpaque == flag4)
					{
						bool flag5 = IsHiding;
						num2 = ((isPrevHiding != flag5) ? 1 : 0) & 1;
					}
					else
					{
						num2 = 1;
					}
					int num3;
					if ((num2 | (forceUpdate ? 1 : 0)) == 0)
					{
						num3 = (flag4 ? 1 : 0);
					}
					else
					{
						global::UnityEngine.Renderer[] array2 = renderers;
						int num4 = 0;
						long num5 = 0L;
						while (num4 < array2.Length)
						{
							global::UnityEngine.Renderer renderer = array2[(nint)num5];
							global::UnityEngine.Material sharedMaterial = renderer.sharedMaterial;
							global::System.Collections.Generic.Dictionary<global::UnityEngine.Renderer, global::Sekai.Core.MusicItemModel.MusicItemMaterialData> dictionary = materialDict;
							bool flag6 = IsOpaque;
							MusicItemMaterialData musicItemMaterialData = dictionary[renderer];
							global::UnityEngine.Material material = (flag6 ? musicItemMaterialData.opaqueMaterial : musicItemMaterialData.transparentMaterial);
							// ReSekai: no material when its shader is missing from the build; the renderer keeps the one it has.
							if (material != null)
							{
								material.CopyPropertiesFromMaterial(sharedMaterial);
								material.SetFloat(TransparencyId, 0f);
								renderer.sharedMaterial = material;
							}
							array2 = renderers;
							num4++;
							num5++;
						}
						num3 = (IsOpaque ? 1 : 0);
					}
					if (num3 == 0)
					{
						global::Sekai.Rendering.SekaiMusicItemSettings.RegisterTransparentMusicItem(this);
						if (IsOpaque)
						{
							num6 = 0;
						}
						else
						{
							float num7 = opacity;
							float num8 = prevTransparency;
							float epsilon = global::UnityEngine.Mathf.Epsilon;
							num6 = ((global::System.Math.Abs(num7 - num8) > epsilon) ? 1 : 0) & 1;
						}
					}
					else
					{
						num6 = 0;
					}
					global::UnityEngine.Vector2 vector = uvScale;
					global::UnityEngine.Vector2 vector2 = prevUvScale;
					float epsilon2 = global::UnityEngine.Mathf.Epsilon;
					if ((vector.x - vector2.x) * (vector.x - vector2.x) + (vector.y - vector2.y) * (vector.y - vector2.y) > epsilon2)
					{
						if ((num6 | (forceUpdate ? 1 : 0)) != 0)
						{
							num9 = 0;
							flag7 = false;
							goto IL_0674;
						}
						flag7 = false;
						array3 = renderers;
						num10 = 0;
						num11 = 0L;
					}
					else
					{
						global::UnityEngine.Vector2 vector3 = uvOffset;
						global::UnityEngine.Vector2 vector4 = prevUvOffset;
						if ((num6 | (forceUpdate ? 1 : 0)) != 0)
						{
							uint num12 = ((!((vector3.x - vector4.x) * (vector3.x - vector4.x) + (vector3.y - vector4.y) * (vector3.y - vector4.y) > epsilon2)) ? 1u : 0u) & 1u;
							flag7 = !((vector3.x - vector4.x) * (vector3.x - vector4.x) + (vector3.y - vector4.y) * (vector3.y - vector4.y) > epsilon2);
							num9 = (int)num12;
							goto IL_0674;
						}
						flag7 = !((vector3.x - vector4.x) * (vector3.x - vector4.x) + (vector3.y - vector4.y) * (vector3.y - vector4.y) > epsilon2);
						array3 = renderers;
						num10 = 0;
						num11 = 0L;
					}
					goto IL_06df;
				}
				action = (global::UnityEngine.Renderer r, int _) =>
				{
					r.enabled = false;
				};
			}
			else
			{
				action = (global::UnityEngine.Renderer r, int _) =>
				{
					r.enabled = false;
				};
			}
			array.ForEach(action);
			return;
			IL_06df:
			while (num10 < array3.Length)
			{
				global::UnityEngine.Material[] sharedMaterials = array3[(nint)num11].sharedMaterials;
				if (sharedMaterials.Length >= 1)
				{
					long num13 = 0L;
					while (true)
					{
						if (!flag7)
						{
							sharedMaterials[(nint)num13].SetTextureScale("_MainTex", uvScale);
							sharedMaterials[(nint)num13].SetTextureOffset("_MainTex", uvOffset);
						}
						if ((num6 | (forceUpdate ? 1 : 0)) != 0)
						{
							sharedMaterials[(nint)num13].SetFloat(TransparencyId, opacity);
						}
						if (num13 + 1L >= sharedMaterials.Length)
						{
							break;
						}
						num13++;
					}
				}
				array3 = renderers;
				num11 = (uint)(num10 + 1);
				num10++;
			}
			goto IL_08cb;
			IL_0674:
			if (num9 != 0)
			{
				array3 = renderers;
				num10 = 0;
				num11 = 0L;
				goto IL_06df;
			}
			IL_08cb:
			if ((num6 | (forceUpdate ? 1 : 0)) != 0)
			{
				prevTransparency = opacity;
			}
			if (!flag7)
			{
				global::UnityEngine.Vector2 vector5 = uvScale;
				global::UnityEngine.Vector2 vector6 = uvOffset;
				prevUvScale.x = vector5.x;
				prevUvScale.y = vector5.y;
				prevUvOffset.x = vector6.x;
				prevUvOffset.y = vector6.y;
			}
		}

		private void UpdateMaterialForNonDefaultShader(bool forceUpdate = false)
		{
			global::UnityEngine.Renderer[] array = renderers;
			if (array == null)
			{
				renderers = gameObject.GetComponentsInChildren<global::UnityEngine.Renderer>(includeInactive: true);
				array = renderers;
				if (array == null)
				{
					return;
				}
			}
			if (MeshVisible)
			{
				array.ForEach((global::UnityEngine.Renderer r, int _) =>
				{
					r.enabled = true;
				});
				global::UnityEngine.Vector2 vector = uvScale;
				global::UnityEngine.Vector2 vector2 = prevUvScale;
				float epsilon = global::UnityEngine.Mathf.Epsilon;
				global::UnityEngine.Renderer[] array2;
				int num;
				long num2;
				if (!((vector.x - vector2.x) * (vector.x - vector2.x) + (vector.y - vector2.y) * (vector.y - vector2.y) > epsilon))
				{
					global::UnityEngine.Vector2 vector3 = uvOffset;
					global::UnityEngine.Vector2 vector4 = prevUvOffset;
					if ((vector3.x - vector4.x) * (vector3.x - vector4.x) + (vector3.y - vector4.y) * (vector3.y - vector4.y) > epsilon)
					{
						array2 = renderers;
						num = 0;
						num2 = 0L;
					}
					else
					{
						if (!forceUpdate)
						{
							return;
						}
						array2 = renderers;
						num = 0;
						num2 = 0L;
					}
				}
				else
				{
					array2 = renderers;
					num = 0;
					num2 = 0L;
				}
				while (num < array2.Length)
				{
					global::UnityEngine.Material[] sharedMaterials = array2[(nint)num2].sharedMaterials;
					if (sharedMaterials != null && sharedMaterials.Length >= 1)
					{
						long num3 = 0L;
						while (true)
						{
							global::UnityEngine.Material material = sharedMaterials[(nint)num3];
							if (!(material == null) && material.HasProperty("_MainTex"))
							{
								material.SetTextureScale("_MainTex", uvScale);
								material.SetTextureOffset("_MainTex", uvOffset);
							}
							if (num3 + 1L >= sharedMaterials.Length)
							{
								break;
							}
							num3++;
						}
					}
					array2 = renderers;
					num2 = (uint)(num + 1);
					num++;
				}
				global::UnityEngine.Vector2 vector5 = uvScale;
				global::UnityEngine.Vector2 vector6 = uvOffset;
				prevUvScale.x = vector5.x;
				prevUvScale.y = vector5.y;
				prevUvOffset.x = vector6.x;
				prevUvOffset.y = vector6.y;
			}
			else
			{
				array.ForEach((global::UnityEngine.Renderer r, int _) =>
				{
					r.enabled = false;
				});
			}
		}

		private void SetupMaterialData()
		{
			global::UnityEngine.Renderer[] array = renderers;
			if (array == null)
			{
				renderers = gameObject.GetComponentsInChildren<global::UnityEngine.Renderer>(includeInactive: true);
				array = renderers;
				if (array == null)
				{
					return;
				}
			}
			if (materialDict == null)
			{
				materialDict = new global::System.Collections.Generic.Dictionary<global::UnityEngine.Renderer, global::Sekai.Core.MusicItemModel.MusicItemMaterialData>();
				array = renderers;
			}
			long num = 0L;
			while (true)
			{
				int num2 = array.Length;
				if (num >= num2)
				{
					return;
				}
				if ((uint)num >= (uint)num2)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				global::System.Collections.Generic.Dictionary<global::UnityEngine.Renderer, global::Sekai.Core.MusicItemModel.MusicItemMaterialData> dictionary = materialDict;
				if (dictionary == null)
				{
					break;
				}
				global::UnityEngine.Renderer key = array[(nint)num];
				if (!dictionary.ContainsKey(key))
				{
					MusicItemMaterialData musicItemMaterialData = new MusicItemMaterialData();
					// ReSekai: this build has no shader named Sekai/Live/Character/Toon (the app's own copy is the Hidden/ one,
					// and the patched bundles' materials carry their toon shader), so CreateEngineMaterial(name) returned null
					// and the first material swap threw in Start (MV 681 and 769, 2026-12-14): the item could then never turn
					// transparent. The item's own shader, the one it is drawn with, stands in.
					global::UnityEngine.Shader opaqueShader = global::UnityEngine.Shader.Find(OpaqueShaderName);
					if (opaqueShader == null && key != null && key.sharedMaterial != null) opaqueShader = key.sharedMaterial.shader;
					if (opaqueShader == null) opaqueShader = global::UnityEngine.Shader.Find("Hidden/" + OpaqueShaderName);
					if (!reSekaiShaderLogged && opaqueShader != null && opaqueShader.name != OpaqueShaderName)
					{
						reSekaiShaderLogged = true;
						global::UnityEngine.Debug.Log("[MusicItemModel] no " + OpaqueShaderName + " in this build: opaque items use " + opaqueShader.name);
					}
					musicItemMaterialData.opaqueMaterial = opaqueShader != null ? global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(opaqueShader) : null;
					musicItemMaterialData.transparentMaterial = global::UnityEngine.Rendering.CoreUtils.CreateEngineMaterial(TransparentShaderName);
					materialDict.Add(key, musicItemMaterialData);
				}
				array = renderers;
				num++;
			}
			throw new global::System.NullReferenceException();
		}

		public void UpdateReflection()
		{
			global::UnityEngine.Renderer[] array = renderers;
			if (array == null)
			{
				return;
			}
			int num = 0;
			long num2 = 0L;
			while (num < array.Length)
			{
				global::UnityEngine.Material sharedMaterial = array[(nint)num2].sharedMaterial;
				foreach (global::Sekai.Rendering.ISekaiCharacterReflectionOff currentCharacterReflectionOff in SekaiCharacterReflectionOffSettings.CurrentCharacterReflectionOffs)
				{
					if (currentCharacterReflectionOff.FormationId != formationId)
					{
						continue;
					}
					sharedMaterial.SetInt(CharacterReflectionOffId, 1);
					return;
				}
				sharedMaterial.SetInt(CharacterReflectionOffId, 0);
				array = renderers;
				num2 = (uint)(num + 1);
				num++;
			}
		}

		public void UpdateReflectionColorBlend(global::Sekai.Core.Live.ReflectionBlendMode mode, global::UnityEngine.Color color)
		{
			if (renderers.IsNullOrEmpty())
			{
				renderers = gameObject.GetComponentsInChildren<global::UnityEngine.Renderer>(includeInactive: true);
			}
			global::UnityEngine.Renderer[] array = renderers;
			if (array.Length < 1)
			{
				return;
			}
			long num = 0L;
			int num2 = 0;
			while (true)
			{
				global::UnityEngine.Material[] sharedMaterials = array[(nint)num].sharedMaterials;
				if (sharedMaterials.Length >= 1)
				{
					long num3 = 0L;
					int num4 = 0;
					while (true)
					{
						global::UnityEngine.Material material = sharedMaterials[(nint)num3];
						int value;
						int value2;
						int value3;
						if (material.GetShaderPassEnabled("MusicItem-Caster"))
						{
							int num5 = ((material.HasProperty(ReflectionColorBlendShaderPropertyId.ReflectionCasterSrcBlendId) && material.HasProperty(ReflectionColorBlendShaderPropertyId.ReflectionCasterDstBlendId)) ? 1 : 0);
							if (((material.HasProperty(ReflectionColorBlendShaderPropertyId.StencilPassOperationId) ? 1 : 0) & num5) != 0 && material.HasProperty(ReflectionColorBlendShaderPropertyId.ReflectionBlendColorId) && material.HasProperty(ReflectionColorBlendShaderPropertyId.BlendModeId))
							{
								material.SetInt(ReflectionColorBlendShaderPropertyId.BlendModeId, (int)mode);
								if ((uint)mode <= 3u)
								{
									switch (mode)
									{
									case global::Sekai.Core.Live.ReflectionBlendMode.Multiplication:
										value = 2;
										value2 = 0;
										goto IL_0313;
									case global::Sekai.Core.Live.ReflectionBlendMode.Additive:
										value3 = 1;
										value = 1;
										value2 = 1;
										goto IL_0343;
									case global::Sekai.Core.Live.ReflectionBlendMode.Normal:
										{
											value = 5;
											value2 = 10;
											goto IL_0313;
										}
										IL_0313:
										value3 = 1;
										goto IL_0343;
									}
								}
								value3 = 0;
								value = 1;
								value2 = 10;
								goto IL_0343;
							}
						}
						IL_03b1:
						if (num4 + 1 >= sharedMaterials.Length)
						{
							break;
						}
						num3 = (uint)(num4 + 1);
						num4++;
						continue;
						IL_0343:
						material.SetInt(ReflectionColorBlendShaderPropertyId.StencilPassOperationId, value3);
						material.SetInt(ReflectionColorBlendShaderPropertyId.ReflectionCasterSrcBlendId, value);
						material.SetInt(ReflectionColorBlendShaderPropertyId.ReflectionCasterDstBlendId, value2);
						material.SetColor(ReflectionColorBlendShaderPropertyId.ReflectionBlendColorId, color);
						goto IL_03b1;
					}
				}
				if (num2 + 1 >= array.Length)
				{
					break;
				}
				num = (uint)(num2 + 1);
				num2++;
			}
		}

		private void Update()
		{
			if (!useNonDefaultShader)
			{
				global::Sekai.Rendering.SekaiMusicItemSettings.UnregisterTransparentMusicItem(this);
			}
		}

		private void LateUpdate()
		{
			if (useNonDefaultShader)
			{
				UpdateMaterialForNonDefaultShader();
				return;
			}
			UpdateMaterial();
			UpdateReflection();
		}

		public void SetOpacity(float opacity)
		{
			this.opacity = opacity;
		}

		public void UpdateMeshVisible(bool meshVisible)
		{
			MeshVisible = meshVisible;
		}

		public void SetUVScaleAndOffset(global::UnityEngine.Vector2 scale, global::UnityEngine.Vector2 offset)
		{
			uvScale = scale;
			uvOffset = offset;
		}

		public void SetUseNonDefaultShader(bool use)
		{
			if (use)
			{
				ValidateNonDefaultShaders();
			}
			useNonDefaultShader = use;
		}

		private void ValidateNonDefaultShaders()
		{
			global::UnityEngine.Renderer[] array = renderers;
			if (array == null)
			{
				renderers = gameObject.GetComponentsInChildren<global::UnityEngine.Renderer>(includeInactive: true);
				array = renderers;
			}
			int num = array.Length;
			if (num == 0 || num < 1)
			{
				return;
			}
			int num2 = 0;
			long num3 = 0L;
			while (true)
			{
				if ((uint)num2 >= (uint)num)
				{
					throw new global::System.IndexOutOfRangeException();
				}
				global::UnityEngine.Material[] sharedMaterials = array[(nint)num3].sharedMaterials;
				if (sharedMaterials != null)
				{
					int num4 = sharedMaterials.Length;
					if (num4 != 0 && num4 >= 1)
					{
						long num5 = 0L;
						while (true)
						{
							global::UnityEngine.Material material = sharedMaterials[(nint)num5];
							if (!(material == null) && !(material.shader == null))
							{
								string shaderName = material.shader.name;
								if (!IsDefaultShader(shaderName) && !IsAllowedNonDefaultShader(shaderName))
								{
									ApplyErrorShader(material);
								}
							}
							if (num5 + 1L >= sharedMaterials.Length)
							{
								break;
							}
							num5++;
						}
					}
				}
				array = renderers;
				num = array.Length;
				if (num2 + 1 >= num)
				{
					break;
				}
				num3 = (uint)(num2 + 1);
				num2++;
			}
		}

		private bool IsAllowedNonDefaultShader(string shaderName)
		{
			string[] allowedNonDefaultShaderNames = AllowedNonDefaultShaderNames;
			long num = 0L;
			int num2;
			while (true)
			{
				num2 = allowedNonDefaultShaderNames.Length;
				if (num >= num2)
				{
					break;
				}
				if (allowedNonDefaultShaderNames[(nint)num] == shaderName)
				{
					return num < num2;
				}
				allowedNonDefaultShaderNames = AllowedNonDefaultShaderNames;
				num++;
			}
			return num < num2;
		}

		private void ApplyErrorShader(global::UnityEngine.Material material)
		{
			if (errorShader == null)
			{
				errorShader = global::UnityEngine.Shader.Find(ErrorShaderName);
			}
			material.shader = errorShader;
		}

		private bool IsDefaultShader(string shaderName)
		{
			if (shaderName == OpaqueShaderName)
			{
				return true;
			}
			return shaderName == TransparentShaderName;
		}
	}
}
