namespace Sekai.Rendering
{
	// Passthrough (MR see-through) switch for the custom Sekai URP renderer. Lives inside the URP
	// assembly so the render passes (SekaiBuffer / Mysekai* passes / SekaiRenderer) can read it
	// directly (Assembly-CSharp cannot be referenced from here, but can set this from outside).
	// Default false => byte-for-byte original opaque rendering (PC / non-passthrough unaffected).
	public static class SekaiPassthrough
	{
		public static volatile bool Enabled = false;
	}
}
