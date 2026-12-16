using System;
using System.Collections.Generic;
using UnityEngine;

namespace CP
{
	public class SingletonManager : SingletonMonoBehaviour<SingletonManager>
	{
		protected global::System.Collections.Generic.Dictionary<global::System.Type, global::CP.ISingletonMonoBehaviour> singletons;

		public int Count => singletons.Count;

		public static void CreateInstance<A>() where A : SingletonManager
		{
			new global::UnityEngine.GameObject("SingletonManager").AddComponent<A>();
		}

		public override void OnInitialize()
		{
			singletons = new global::System.Collections.Generic.Dictionary<global::System.Type, global::CP.ISingletonMonoBehaviour>();
		}

		public static SingletonManager CreateManager(global::UnityEngine.Transform parent = null)
		{
			global::System.Type typeFromHandle = typeof(SingletonManager);
			global::UnityEngine.GameObject gameObject = new global::UnityEngine.GameObject(typeFromHandle.Name);
			if (parent != null)
			{
				gameObject.transform.parent = parent;
			}
			SingletonManager singletonManager = gameObject.AddComponent<SingletonManager>();
			singletonManager.SetupInstance();
			if (!singletonManager.singletons.ContainsKey(typeFromHandle))
			{
				singletonManager.singletons.Add(typeFromHandle, singletonManager);
			}
			return singletonManager;
		}

		public void Create<T>()
		{
			global::System.Type typeFromHandle = typeof(T);
			// ReSekai: a singleton that was asked for before its turn already exists (ApplicationLogger stamps every logged
			// error with MasterDataManager's clock, so one error during start-up creates it early). A second one would
			// destroy itself in Awake and throw below, and the caller would skip the rest of its start-up.
			// One that was destroyed since (the chart editor's event dispatcher destroys itself, scene singletons go with
			// their scene) is still listed here: it makes way for a new one.
			if (singletons.TryGetValue(typeFromHandle, out ISingletonMonoBehaviour listed))
			{
				if (!GameObjectUtility.IsNull(listed) && !GameObjectUtility.IsNull(listed.MonoBehaviour))
				{
					return;
				}
				singletons.Remove(typeFromHandle);
			}
			global::UnityEngine.GameObject gameObject = new global::UnityEngine.GameObject(typeFromHandle.Name, typeFromHandle);
			gameObject.transform.parent = transform;
			global::UnityEngine.Component component = gameObject.GetComponent(typeFromHandle);
			if (component is null)
			{
				throw new global::System.NullReferenceException();
			}
			if (!(component is ISingletonMonoBehaviour singletonMonoBehaviour))
			{
				throw new global::System.InvalidCastException();
			}
			singletonMonoBehaviour.SetupInstance();
			if (!singletons.ContainsKey(typeFromHandle))
			{
				singletons.Add(typeFromHandle, singletonMonoBehaviour);
			}
		}

		public void Destroy<T>()
		{
			global::System.Type typeFromHandle = typeof(T);
			if (!singletons.ContainsKey(typeFromHandle))
			{
				return;
			}
			ISingletonMonoBehaviour singletonMonoBehaviour = singletons[typeFromHandle];
			if (!GameObjectUtility.IsNull(singletonMonoBehaviour))
			{
				if (GameObjectUtility.IsNull(singletonMonoBehaviour.MonoBehaviour))
				{
					singletons.Remove(typeFromHandle);
					return;
				}
				singletonMonoBehaviour.OnFinalize();
				UnityEngine.Object.Destroy(singletonMonoBehaviour.MonoBehaviour.gameObject);
			}
			singletons.Remove(typeFromHandle);
		}

		protected void DestroyAll()
		{
			foreach (ISingletonMonoBehaviour value in singletons.Values)
			{
				if (!GameObjectUtility.IsNull(value) && !GameObjectUtility.IsNull(value.MonoBehaviour))
				{
					value.OnFinalize();
					UnityEngine.Object.Destroy(value.MonoBehaviour.gameObject);
				}
			}
			singletons.Clear();
		}
	}
}
