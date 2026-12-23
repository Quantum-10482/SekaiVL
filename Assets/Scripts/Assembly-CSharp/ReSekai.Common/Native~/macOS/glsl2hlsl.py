# glsl2hlsl.py: turns the GLSLPROGRAM blocks of ShaderLab files (GLSL as Unity's HLSLcc writes it for GLES3, variants merged
# with #if defined(KEYWORD)) into HLSLPROGRAM blocks that Unity compiles for any graphics API. Everything outside
# GLSLPROGRAM ... ENDGLSL stays byte-identical. Nothing is per shader: unknown constructs stop with an error. Files whose
# programs need an OpenGL ES only extension (GLES_ONLY below) are left as they are.
#
#   python3 glsl2hlsl.py <in.shader> <out.shader>        one file
#   python3 glsl2hlsl.py --check <files...>             convert in memory, report failures
#   python3 glsl2hlsl.py --inplace <list file>          convert every file named in the list in place (all or none:
#                                                       nothing is written unless every file converts); exit 1 on failure
# ReSekaiMacBuild runs --inplace on the project's GLSL-only shaders before a macOS build and puts the originals back after.
import re, sys

TYPEMAP = {}
for n in '234':
    TYPEMAP['vec' + n] = 'float' + n; TYPEMAP['ivec' + n] = 'int' + n; TYPEMAP['uvec' + n] = 'uint' + n; TYPEMAP['bvec' + n] = 'bool' + n
SCALARS = {'float': 'float', 'int': 'int', 'uint': 'uint', 'bool': 'bool'}
CTORS = dict(TYPEMAP, **SCALARS)
SAMPLERS = {'sampler2D': ('Texture2D', 'SamplerState'), 'sampler3D': ('Texture3D', 'SamplerState'),
            'samplerCube': ('TextureCube', 'SamplerState'), 'sampler2DArray': ('Texture2DArray', 'SamplerState'),
            'sampler2DShadow': ('Texture2D', 'SamplerComparisonState'), 'samplerCubeShadow': ('TextureCube', 'SamplerComparisonState'),
            'sampler2DArrayShadow': ('Texture2DArray', 'SamplerComparisonState'), 'sampler2DMS': ('Texture2DMS<float4>', None)}
RENAME = {'fract': 'frac', 'inversesqrt': 'rsqrt', 'roundEven': 'round', 'dFdx': 'ddx', 'dFdy': 'ddy', 'mix': 'lerp',
          'floatBitsToUint': 'asuint', 'floatBitsToInt': 'asint', 'uintBitsToFloat': 'asfloat', 'intBitsToFloat': 'asfloat',
          'mod': 'rs_mod'}
VERT_IN = {'POSITION': 'POSITION', 'NORMAL': 'NORMAL', 'TANGENT': 'TANGENT', 'COLOR': 'COLOR', 'BLENDWEIGHTS': 'BLENDWEIGHTS',
           'BLENDINDICES': 'BLENDINDICES'}
# The source of a full-screen pass (URP's Blitter name). The GLSL keeps no sampler state; URP's own shaders read this
# texture through an inline linear clamp sampler, and passes that read outside 0..1 or between texels (blur taps,
# aberration) depend on it: with the texture's own state (point, repeat) they wrap at the borders and fringe at edges.
CLAMPED = {'_BlitTexture'}
STATIC_MACROS = {'HLSLCC_ENABLE_UNIFORM_BUFFERS': True, 'UNITY_SUPPORTS_UNIFORM_LOCATION': True, 'GL_EXT_shader_texture_lod': False}
PRELUDE = r'''#define rs_mod(x, y) ((x) - (y) * floor((x) / (y)))
#define lessThan(a, b) ((a) < (b))
#define lessThanEqual(a, b) ((a) <= (b))
#define greaterThan(a, b) ((a) > (b))
#define greaterThanEqual(a, b) ((a) >= (b))
#define equal(a, b) ((a) == (b))
#define notEqual(a, b) ((a) != (b))
#ifndef UNITY_RUNTIME_INSTANCING_ARRAY_SIZE
#define UNITY_RUNTIME_INSTANCING_ARRAY_SIZE 250
#endif
float4 rs_pad(float v) { return float4(v, 0, 0, 0); } float4 rs_pad(float2 v) { return float4(v, 0, 0); } float4 rs_pad(float3 v) { return float4(v, 0); } float4 rs_pad(float4 v) { return v; }
int4 rs_pad(int v) { return int4(v, 0, 0, 0); } int4 rs_pad(int2 v) { return int4(v, 0, 0); } int4 rs_pad(int3 v) { return int4(v, 0); } int4 rs_pad(int4 v) { return v; }
uint4 rs_pad(uint v) { return uint4(v, 0, 0, 0); } uint4 rs_pad(uint2 v) { return uint4(v, 0, 0); } uint4 rs_pad(uint3 v) { return uint4(v, 0); } uint4 rs_pad(uint4 v) { return v; }
float4 rs_tex(Texture2D t, SamplerState s, float2 c) { return t.Sample(s, c); }
float4 rs_tex(Texture3D t, SamplerState s, float3 c) { return t.Sample(s, c); }
float4 rs_tex(TextureCube t, SamplerState s, float3 c) { return t.Sample(s, c); }
float4 rs_tex(Texture2DArray t, SamplerState s, float3 c) { return t.Sample(s, c); }
float rs_tex(Texture2D t, SamplerComparisonState s, float3 c) { return t.SampleCmpLevelZero(s, c.xy, c.z); }
float rs_tex(TextureCube t, SamplerComparisonState s, float4 c) { return t.SampleCmpLevelZero(s, c.xyz, c.w); }
float rs_tex(Texture2DArray t, SamplerComparisonState s, float4 c) { return t.SampleCmpLevelZero(s, c.xyz, c.w); }
float4 rs_texb(Texture2D t, SamplerState s, float2 c, float b) { return t.SampleBias(s, c, b); }
float4 rs_texb(Texture3D t, SamplerState s, float3 c, float b) { return t.SampleBias(s, c, b); }
float4 rs_texb(TextureCube t, SamplerState s, float3 c, float b) { return t.SampleBias(s, c, b); }
float4 rs_texb(Texture2DArray t, SamplerState s, float3 c, float b) { return t.SampleBias(s, c, b); }
float4 rs_texl(Texture2D t, SamplerState s, float2 c, float l) { return t.SampleLevel(s, c, l); }
float4 rs_texl(Texture3D t, SamplerState s, float3 c, float l) { return t.SampleLevel(s, c, l); }
float4 rs_texl(TextureCube t, SamplerState s, float3 c, float l) { return t.SampleLevel(s, c, l); }
float4 rs_texl(Texture2DArray t, SamplerState s, float3 c, float l) { return t.SampleLevel(s, c, l); }
float rs_texl(Texture2D t, SamplerComparisonState s, float3 c, float l) { return t.SampleCmpLevelZero(s, c.xy, c.z); }
float4 rs_fetch(Texture2D t, int2 c, int l) { return t.Load(int3(c, l)); }
float4 rs_fetch(Texture3D t, int3 c, int l) { return t.Load(int4(c, l)); }
float4 rs_fetch(Texture2DArray t, int3 c, int l) { return t.Load(int4(c, l)); }
float4 rs_fetch(Texture2DMS<float4> t, int2 c, int i) { return t.Load(c, i); }
float4 rs_gather0(Texture2D t, SamplerState s, float2 c) { return t.GatherRed(s, c); }
float4 rs_gather1(Texture2D t, SamplerState s, float2 c) { return t.GatherGreen(s, c); }
float4 rs_gather2(Texture2D t, SamplerState s, float2 c) { return t.GatherBlue(s, c); }
float4 rs_gather3(Texture2D t, SamplerState s, float2 c) { return t.GatherAlpha(s, c); }
uint packHalf2x16(float2 v) { return f32tof16(v.x) | (f32tof16(v.y) << 16); }
float2 unpackHalf2x16(uint u) { return float2(f16tof32(u & 0xffffu), f16tof32(u >> 16)); }
int bitfieldInsert(int b, int i, int o, int n) { uint m = n >= 32 ? 0xffffffffu : (((1u << n) - 1u) << o); return int((uint(b) & ~m) | ((uint(i) << o) & m)); }
uint bitfieldInsert(uint b, uint i, int o, int n) { uint m = n >= 32 ? 0xffffffffu : (((1u << n) - 1u) << o); return (b & ~m) | ((i << o) & m); }
uint bitfieldExtract(uint v, int o, int n) { return n >= 32 ? (v >> o) : ((v >> o) & ((1u << n) - 1u)); }
int bitfieldExtract(int v, int o, int n) { return n >= 32 ? (v >> o) : ((v << (32 - o - n)) >> (32 - n)); }
'''

class Fail(Exception): pass

def find_close(s, i, open_ch='(', close_ch=')'):
    """s[i] == open_ch; returns index of the matching close."""
    d = 0
    for k in range(i, len(s)):
        c = s[k]
        if c == open_ch: d += 1
        elif c == close_ch:
            d -= 1
            if d == 0: return k
    raise Fail('unbalanced %s in: %s' % (open_ch, s[:120]))

def split_args(s):
    out, d, cur = [], 0, ''
    for c in s:
        if c in '([': d += 1
        elif c in ')]': d -= 1
        if c == ',' and d == 0: out.append(cur.strip()); cur = ''
        else: cur += c
    if cur.strip(): out.append(cur.strip())
    return out

class Stage:
    def __init__(self, kind, text, prog):
        self.kind, self.text, self.prog = kind, text, prog
        self.ins, self.outs = {}, {}          # name -> (hlsl type, flat)
        self.samplers = {}                    # name -> glsl sampler type
        self.images = {}                      # name -> hlsl element type
        self.ssbo = {}                        # member name -> buffer name
        self.builtins = set()

    # ---- expressions -----------------------------------------------------------------------------------------
    def expr(self, s):
        s = re.sub(r'\b(highp|mediump|lowp)\s+', '', s)
        s = self.calls(s)
        s = self.matrices(s)
        for m, b in self.ssbo.items(): s = re.sub(r'\b%s\s*\[' % re.escape(m), b + '[', s)
        s = re.sub(r'\b([biu]?)vec([234])\b', lambda m: {'': 'float', 'i': 'int', 'u': 'uint', 'b': 'bool'}[m.group(1)] + m.group(2), s)
        for g in re.findall(r'\bgl_\w+', s):
            if g not in ('gl_Position', 'gl_VertexID', 'gl_InstanceID', 'gl_FragCoord', 'gl_FragDepth'): raise Fail('builtin ' + g)
            self.builtins.add(g)
        return s

    def calls(self, s):
        """Rewrites constructors, renamed builtins and texture functions, innermost arguments first."""
        out, i = '', 0
        pat = re.compile(r'\b([A-Za-z_]\w*)\s*\(')
        while True:
            m = pat.search(s, i)
            if not m: return out + s[i:]
            name = m.group(1); op = m.end() - 1
            if i < m.start() and s[m.start() - 1] == '.': name = '.' + name   # method-like (not in GLSL, but be safe)
            cl = find_close(s, op)
            args = split_args(self.calls(s[op + 1:cl]))
            out += s[i:m.start()] + self.call(name, args)
            i = cl + 1

    def call(self, name, a):
        j = ', '.join(a)
        if name in CTORS:
            t = CTORS[name]
            if len(a) == 1: return '((%s)(%s))' % (t, a[0])
            return '%s(%s)' % (t, j)
        if name in RENAME: return '%s(%s)' % (RENAME[name], j)
        if name == 'atan' and len(a) == 2: return 'atan2(%s)' % j
        if name in ('texture', 'textureLod', 'texelFetch', 'textureGather', 'textureGrad', 'textureProj', 'textureOffset', 'textureLodOffset', 'texelFetchOffset', 'textureSize'):
            return self.tex(name, a)
        if name == 'imageStore':
            t = a[0]; v = a[2]
            el = self.images.get(t)
            if not el: raise Fail('imageStore on unknown image ' + t)
            return '%s[%s] = (%s)%s' % (t, a[1], el, ('(%s).x' % v) if el == 'float' else v)
        if name in ('texture2D', 'texture2DLodEXT', 'textureCube', 'shadow2D', 'texture2DProj'): raise Fail('old texture function ' + name)
        return '%s(%s)' % (name, j)

    def tex(self, fn, a):
        s = a[0]
        if s not in self.samplers: raise Fail('%s on unknown sampler %s' % (fn, s))
        smp = 'sampler' + s
        if self.prog.screen and s in CLAMPED: smp = 'sampler_LinearClamp'; self.inline_clamp = True
        if fn == 'texture':
            if len(a) == 2: return 'rs_tex(%s, %s, %s)' % (s, smp, a[1])
            if len(a) == 3: return 'rs_texb(%s, %s, %s, %s)' % (s, smp, a[1], a[2])
        if fn == 'textureLod' and len(a) == 3: return 'rs_texl(%s, %s, %s, %s)' % (s, smp, a[1], a[2])
        if fn == 'texelFetch' and len(a) == 3: return 'rs_fetch(%s, %s, %s)' % (s, a[1], a[2])
        if fn == 'textureGather':
            comp = a[2] if len(a) > 2 else '0'
            if comp not in ('0', '1', '2', '3'): raise Fail('textureGather component ' + comp)
            return 'rs_gather%s(%s, %s, %s)' % (comp, s, smp, a[1])
        raise Fail('texture function %s(%d args)' % (fn, len(a)))

    def matrices(self, s):
        """hlslcc_mtx4x4NAME[k] holds column k of matrix NAME; Unity binds the matrix itself by NAME."""
        out, i = '', 0
        pat = re.compile(r'hlslcc_mtx4x4(\w+)\s*\[')
        while True:
            m = pat.search(s, i)
            if not m: return out + s[i:]
            name = m.group(1); ob = m.end() - 1; cb = find_close(s, ob, '[', ']'); k = s[ob + 1:cb].strip()
            pre = s[i:m.start()]
            if pre.endswith('.'):
                # member of a struct (instancing arrays): take the whole base expression in front of the dot
                j = len(pre) - 1; d = 0
                while j > 0:
                    c = pre[j - 1]
                    if c == ']': d += 1
                    elif c == '[': d -= 1
                    elif d == 0 and not (c.isalnum() or c in '_.'): break
                    j -= 1
                base = pre[j:]
                out += pre[:j] + 'transpose(%s%s)[%s]' % (base, name, k)
            else:
                n = self.prog.matsize.get(name, 4)
                if n == 4: out += pre + 'transpose(%s)[%s]' % (name, k)
                else: out += pre + 'transpose(%s[(%s) / 4])[(%s) %% 4]' % (name, k, k)
            i = cb + 1

    # ---- declarations ---------------------------------------------------------------------------------------
    def decl_type(self, t, name, dims):
        """A declaration of `t name[dims]` (GLSL types); returns HLSL text without the semicolon."""
        if name.startswith('hlslcc_mtx4x4'):
            real = name[len('hlslcc_mtx4x4'):]
            n = int(dims) if dims and dims.isdigit() else None
            if t != 'vec4' or n is None or n % 4: raise Fail('matrix array %s %s[%s]' % (t, name, dims))
            self.prog.matsize[real] = n
            return 'float4x4 %s%s' % (real, '' if n == 4 else '[%d]' % (n // 4))
        ht = TYPEMAP.get(t, SCALARS.get(t, t))
        return '%s %s%s' % (ht, name, '[%s]' % dims if dims is not None else '')

    def convert(self):
        text = self.text
        # storage buffers (procedural instancing): `buffer NAME { TYPE MEMBER[]; };` -> StructuredBuffer<TYPE> NAME
        def ssbo(m):
            self.ssbo[m.group(3)] = m.group(1)
            return 'RS_SSBO %s %s' % (m.group(2), m.group(1))
        text = re.sub(r'layout\(std430[^)]*\)\s+(?:readonly\s+)?buffer\s+(\w+)\s*\{\s*\n\s*(\w+)\s+(\w+)\[\]\s*;\s*\n\s*\};', ssbo, text)
        out = []
        stack = []            # ['static', value, taken] | ['dyn', infunc at #if, pending at #if]
        def live(frames): return all(e[0] == 'dyn' or e[1] for e in frames)
        infunc = False; pending = False
        infunc = False; pending = False
        for raw in text.split('\n'):
            line = raw.rstrip(); st = line.strip()
            # ---- preprocessor (anywhere)
            if st.startswith('#'):
                m = re.match(r'#\s*(if|ifdef|ifndef|elif|else|endif)\b\s*(.*)$', st)
                if m:
                    d, arg = m.group(1), m.group(2).strip()
                    if d in ('if', 'ifdef', 'ifndef'):
                        if arg in STATIC_MACROS:
                            v = STATIC_MACROS[arg] if d != 'ifndef' else not STATIC_MACROS[arg]
                            stack.append(['static', v, v]); continue
                        if live(stack): out.append(st)
                        stack.append(['dyn', infunc, pending]); continue
                    if not stack: raise Fail('stray ' + st)
                    top = stack[-1]
                    if top[0] == 'static':
                        if d == 'else': top[1] = not top[2]; continue
                        if d == 'endif': stack.pop(); continue
                        raise Fail('#elif on a static macro')
                    if d == 'endif':
                        stack.pop()
                        if live(stack): out.append(st)
                        continue
                    if live(stack[:-1]): out.append(st)
                    infunc, pending = top[1], top[2]   # every branch starts where the #if started
                    continue
                if not live(stack): continue
                if re.match(r'#\s*(version|extension)\b', st): continue
                if re.match(r'#\s*define\s+(HLSLCC_ENABLE_UNIFORM_BUFFERS|UNITY_UNIFORM|UNITY_SUPPORTS_UNIFORM_LOCATION|UNITY_LOCATION|UNITY_BINDING)\b', st): continue
                if re.match(r'#\s*(define|undef)\b', st): out.append(st); continue
                raise Fail('preprocessor line ' + st)
            if not live(stack) or not st: continue
            # ---- function bodies: HLSLcc writes the closing brace in column 0
            if infunc:
                if line == '}': out.append('}'); infunc = False; self.has_main = True
                else: out.append(self.expr(line))
                continue
            if pending:
                if st != '{': raise Fail('expected { after a function header, got ' + st)
                out.append('{'); infunc = True; pending = False; continue
            if re.match(r'precision\s+\w+\s+\w+\s*;', st): continue
            m = re.match(r'RS_SSBO (\w+) (\w+)$', st)
            if m: out.append('StructuredBuffer<%s> %s;' % m.groups()); continue
            if st in ('};', '}'): out.append('};'); continue
            m = re.match(r'(?:UNITY_BINDING\(\d+\)\s+)?uniform\s+(\w+)\s*\{$', st)
            if m: out.append('cbuffer %s {' % m.group(1)); continue
            m = re.match(r'struct\s+(\w+)\s*\{$', st)
            if m: out.append('struct %s {' % m.group(1)); continue
            # samplers and images
            m = re.match(r'(?:UNITY_LOCATION\(\d+\)\s+)?uniform\s+(?:(?:highp|mediump|lowp)\s+)?(sampler\w+)\s+(\w+)\s*;$', st)
            if m:
                t, n = m.groups()
                if t not in SAMPLERS: raise Fail('sampler type ' + t)
                self.samplers[n] = t; tt, ss = SAMPLERS[t]
                out.append('%s %s;' % (tt, n) + (' %s sampler%s;' % (ss, n) if ss else '')); continue
            m = re.match(r'(?:writeonly\s+)?layout\(binding\s*=\s*(\d+),\s*(\w+)\)\s+(?:(?:highp|mediump|lowp)\s+)?uniform\s+image2D\s+(\w+)\s*;$', st)
            if m:
                b, fmt, n = m.groups()
                el = {'r32f': 'float', 'rgba32f': 'float4', 'rgba16f': 'float4', 'rgba8': 'float4'}.get(fmt)
                if not el: raise Fail('image format ' + fmt)
                self.images[n] = el; out.append('RWTexture2D<%s> %s : register(u%s);' % (el, n, b)); continue
            # loose uniforms
            m = re.match(r'uniform\s+(?:(?:highp|mediump|lowp)\s+)?(\w+)\s+(\w+)\s*(?:\[\s*(\w+)\s*\])?\s*;$', st)
            if m: out.append(self.decl_type(m.group(1), m.group(2), m.group(3)) + ';'); continue
            # stage inputs and outputs
            m = re.match(r'(?:layout\(location\s*=\s*\d+\)\s*)?(flat\s+)?(in|out)\s+(?:(?:highp|mediump|lowp)\s+)?(\w+)\s+(\w+)\s*;$', st)
            if m:
                flat, io, t, n = m.groups()
                ht = TYPEMAP.get(t, SCALARS.get(t))
                if not ht: raise Fail('in/out type ' + t)
                d = self.ins if io == 'in' else self.outs
                d.setdefault(n, [set(), bool(flat)])[0].add(ht)
                out.append('static %s %s;' % (ht, n)); out.append('#define RS_DECL_%s 1' % n); continue
            # members (indented: cbuffer and struct members) and globals (column 0)
            m2 = re.match(r'(\w+)\[(\d+)\]\s+(\w+)\s*;$', st)        # GLSL `uint[14] value;`
            if m2 and line.startswith('\t'): out.append('\t%s %s[%s];' % (TYPEMAP.get(m2.group(1), m2.group(1)), m2.group(3), m2.group(2))); continue
            m = re.match(r'(?:UNITY_UNIFORM\s+)?(?:(?:highp|mediump|lowp)\s+)?(\w+)\s+(\w+)\s*(?:\[\s*(\w*)\s*\])?\s*;$', st)
            if m and line[:1] in ('\t', ' '):
                out.append('\t' + self.decl_type(m.group(1), m.group(2), m.group(3)) + ';'); continue
            if m and (m.group(1) in TYPEMAP or m.group(1) in SCALARS) and not st.startswith('UNITY_UNIFORM'):
                out.append('static ' + self.decl_type(m.group(1), m.group(2), m.group(3)) + ';'); continue
            # functions
            m = re.match(r'(?:(?:highp|mediump|lowp)\s+)?(\w+)\s+(\w+)\s*\(([^)]*)\)\s*(\{?)(.*)$', st)
            if m and (m.group(1) in TYPEMAP or m.group(1) in SCALARS or m.group(1) == 'void'):
                rt, fn, params, brace, rest = m.groups()
                oneline = None
                if brace and rest.strip():
                    if not rest.rstrip().endswith('}'): raise Fail('function line ' + st)
                    oneline = rest.rstrip()[:-1]
                if fn == 'main':
                    if params.strip() not in ('', 'void'): raise Fail('main with parameters')
                    head = 'void rs_main()'
                else:
                    ps = []
                    for p in split_args(params):
                        pm = re.match(r'(?:(in|out|inout)\s+)?(?:(?:highp|mediump|lowp)\s+)?(\w+)\s+(\w+)$', p.strip())
                        if not pm: raise Fail('parameter ' + p)
                        ps.append(('%s ' % pm.group(1) if pm.group(1) in ('out', 'inout') else '') + TYPEMAP.get(pm.group(2), SCALARS.get(pm.group(2), pm.group(2))) + ' ' + pm.group(3))
                    head = '%s %s(%s)' % (TYPEMAP.get(rt, SCALARS.get(rt, rt)), fn, ', '.join(ps))
                if oneline is not None: out.append(head + ' { ' + self.expr(oneline) + ' }')
                elif brace: out.append(head + ' {'); infunc = True
                else: out.append(head); pending = True
                continue
            raise Fail('unknown line: ' + st)
        if stack: raise Fail('unclosed #if')
        if infunc or pending: raise Fail('unclosed function')
        self.body = out

    # ---- entry point -----------------------------------------------------------------------------------------
    def entry(self):
        L = []
        # A variant that never assigns gl_FragDepth must not have a depth output: Metal cannot create a pass that draws
        # into a target without a depth attachment when its fragment stage writes depth, and nothing is drawn (URP's
        # CopyDepth writes colour or depth by keyword; 2026-12-15: _CameraDepthTexture stayed empty, so everything that
        # reads the scene depth saw the far plane). The define goes before each assignment, inside whatever #if the
        # assignment is in, so the wrapper below follows the variant.
        if self.kind != 'vertex' and 'gl_FragDepth' in self.builtins:
            marked = []
            for line in self.body:
                if re.search(r'\bgl_FragDepth\s*=(?!=)', line): marked += ['#ifndef RS_DECL_gl_FragDepth', '#define RS_DECL_gl_FragDepth 1', '#endif']
                marked.append(line)
            self.body = marked
        if getattr(self, 'inline_clamp', False): L.append('SamplerState sampler_LinearClamp;')
        for g in sorted(self.builtins):
            L.append('static %s %s;' % ({'gl_Position': 'float4', 'gl_FragCoord': 'float4', 'gl_FragDepth': 'float', 'gl_VertexID': 'int', 'gl_InstanceID': 'int'}[g], g))
        self.globals = L
        W = []
        if self.kind == 'vertex':
            W.append('struct rs_VIn {')
            for n, (ts, f) in sorted(self.ins.items()):
                t = widest(ts, n)
                m = re.match(r'in_([A-Z]+?)(\d*)$', n)
                if not m: raise Fail('vertex input ' + n)
                sem = 'TEXCOORD' + m.group(2) if m.group(1) == 'TEXCOORD' else VERT_IN.get(m.group(1))
                if not sem: raise Fail('vertex input semantic ' + n)
                if m.group(1) in ('COLOR', 'BLENDWEIGHTS', 'BLENDINDICES', 'NORMAL', 'TANGENT', 'POSITION') and m.group(2) not in ('', '0'): raise Fail('vertex input index ' + n)
                W.append('\t%s %s : %s;' % (t, n, sem))
            if 'gl_VertexID' in self.builtins: W.append('\tuint rs_vid : SV_VertexID;')
            if 'gl_InstanceID' in self.builtins: W.append('\tuint rs_iid : SV_InstanceID;')
            W.append('};')
            W.append('struct rs_V2F {\n\tfloat4 gl_Position : SV_POSITION;')
            for n in self.prog.varyings:
                t, f = self.prog.vtype[n]
                W.append('\t%s%s %s : TEXCOORD%d;' % ('nointerpolation ' if f else '', t, n, self.prog.varyings.index(n)))
            W.append('};')
            W.append('rs_V2F rs_vert(rs_VIn i) {')
            for n in sorted(self.ins): W += guard(n, '\t%s = i.%s;' % (n, n))   # narrower declarations truncate
            if 'gl_VertexID' in self.builtins: W.append('\tgl_VertexID = (int)i.rs_vid;')
            if 'gl_InstanceID' in self.builtins: W.append('\tgl_InstanceID = (int)i.rs_iid;')
            W.append('\trs_main();\n\trs_V2F o = (rs_V2F)0;\n\to.gl_Position = gl_Position;')
            if self.prog.screen:
                # Clip space written by hand for GL: depth -w (near) .. w (far) becomes Unity's reversed depth w .. 0 where
                # UNITY_REVERSED_Z is set, 0 .. w elsewhere; on platforms whose texture rows run top-down the picture is
                # turned over so texture coordinates made for GL still meet the right rows (only with Cull Off: turning
                # it over reverses the winding).
                W.append('#if defined(UNITY_REVERSED_Z) || defined(SHADER_API_METAL) || defined(SHADER_API_D3D11) || defined(SHADER_API_VULKAN)')
                W.append('\to.gl_Position.z = (o.gl_Position.w - o.gl_Position.z) * 0.5;')
                if self.prog.cull_off: W.append('\to.gl_Position.y = -o.gl_Position.y;')
                W.append('#endif')
            for n in self.prog.varyings:
                if n in self.outs: W += guard(n, '\to.%s = rs_pad(%s);' % (n, n) if len(self.outs[n][0]) > 1 or widest(self.outs[n][0], n) != self.prog.vtype[n][0] else '\to.%s = %s;' % (n, n))
            W.append('\treturn o;\n}')
        else:
            W.append('struct rs_V2F {\n\tfloat4 rs_pos : SV_POSITION;')
            for n in self.prog.varyings:
                t, f = self.prog.vtype[n]
                W.append('\t%s%s %s : TEXCOORD%d;' % ('nointerpolation ' if f else '', t, n, self.prog.varyings.index(n)))
            W.append('};')
            targets = sorted(n for n in self.outs)
            W.append('struct rs_FOut {')
            for n in targets:
                m = re.match(r'SV_(?:Target|TARGET)(\d)$', n)
                if not m: raise Fail('fragment output ' + n)
                W.append('\t%s %s : SV_Target%s;' % (widest(self.outs[n][0], n), n, m.group(1)))
            if 'gl_FragDepth' in self.builtins: W += guard('gl_FragDepth', '\tfloat rs_depth : SV_Depth;')
            W.append('};')
            W.append('rs_FOut rs_frag(rs_V2F i) {')
            for n in self.prog.varyings:
                if n in self.ins: W += guard(n, '\t%s = i.%s;' % (n, n))
            if 'gl_FragCoord' in self.builtins: W.append('\tgl_FragCoord = float4(i.rs_pos.xyz, 1.0 / i.rs_pos.w);   // GL keeps 1/w there')
            W.append('\trs_main();\n\trs_FOut o = (rs_FOut)0;')
            for n in targets: W += guard(n, '\to.%s = rs_pad(%s);' % (n, n) if len(self.outs[n][0]) > 1 else '\to.%s = %s;' % (n, n))
            if 'gl_FragDepth' in self.builtins: W += guard('gl_FragDepth', '\to.rs_depth = gl_FragDepth;')
            W.append('\treturn o;\n}')
        self.wrapper = W

def guard(name, line):
    return ['#ifdef RS_DECL_%s' % name, line, '#endif']

def widest(types, name):
    base = {re.sub(r'\d$', '', t) for t in types}
    if len(base) != 1: raise Fail('%s has types %s' % (name, sorted(types)))
    return max(types, key=lambda t: int(t[-1]) if t[-1].isdigit() else 1)

class Program:
    def __init__(self, body, cull_off=True):
        self.matsize = {}
        self.cull_off = cull_off
        lines = body.split('\n')
        self.pragmas = [l for l in lines if l.startswith('#pragma')]
        for p in self.pragmas:
            if not re.match(r'#pragma\s+multi_compile\s', p): raise Fail('pragma ' + p)
        stages = {}
        i = 0
        while i < len(lines):
            m = re.match(r'#ifdef (VERTEX|FRAGMENT)$', lines[i])
            if m:
                d = 1; j = i + 1
                while j < len(lines):
                    if re.match(r'#\s*if', lines[j]): d += 1
                    elif re.match(r'#\s*endif', lines[j]):
                        d -= 1
                        if d == 0: break
                    j += 1
                stages[m.group(1)] = '\n'.join(lines[i + 1:j]); i = j
            elif lines[i].strip() and not lines[i].startswith('#pragma'): raise Fail('outside the stages: ' + lines[i])
            i += 1
        if set(stages) != {'VERTEX', 'FRAGMENT'}: raise Fail('stages ' + str(sorted(stages)))
        self.v = Stage('vertex', stages['VERTEX'], self); self.f = Stage('fragment', stages['FRAGMENT'], self)
        # A vertex stage that reads no matrix writes clip space by hand, in GL's convention (full-screen passes).
        self.screen = 'hlslcc_mtx' not in stages['VERTEX']
        # declarations first (matrix sizes are needed by expressions in both stages)
        self.v.convert(); self.f.convert()
        self.varyings = sorted(n for n in self.v.outs if n != 'gl_Position')
        self.vtype = {}
        for n in self.varyings:
            ts = set(self.v.outs[n][0]) | (set(self.f.ins[n][0]) if n in self.f.ins else set())
            self.vtype[n] = (widest(ts, n), self.v.outs[n][1])
        for n in self.f.ins:
            if n not in self.vtype: raise Fail('fragment input %s not written by the vertex stage' % n)
        self.v.entry(); self.f.entry()

    def hlsl(self):
        L = ['#pragma vertex rs_vert', '#pragma fragment rs_frag', '#pragma target 4.5'] + self.pragmas + [PRELUDE.rstrip()]
        for st, mac in ((self.v, 'SHADER_STAGE_VERTEX'), (self.f, 'SHADER_STAGE_FRAGMENT')):
            L.append('#if defined(%s)' % mac)
            L += st.globals + st.body + st.wrapper
            L.append('#endif')
        return '\n'.join(L)

# Android's external images (the GL_OES_EGL_image_external extension: surfaces of the camera and the video decoder) exist
# in OpenGL ES only. A program written for them has nothing to become on another graphics API, so its file stays as it is:
# no program there, as on any device without the extension.
GLES_ONLY = 'GL_OES_EGL_image_external'
class Skip(Exception): pass

def convert_file(text):
    if GLES_ONLY in text: raise Skip('uses ' + GLES_ONLY + ' (OpenGL ES only), left as it is')
    def rep(m):
        # the ShaderLab state of the pass this program belongs to (read only)
        head = text[text.rfind('Pass {', 0, m.start()):m.start()]
        culls = re.findall(r'^\s*Cull\s+(\w+)', head, re.M)
        return 'HLSLPROGRAM\n' + Program(m.group(1), cull_off=bool(culls) and culls[-1] == 'Off').hlsl() + '\nENDHLSL'
    new, n = re.subn(r'GLSLPROGRAM\n(.*?)\nENDGLSL', rep, text, flags=re.S)
    if not n: raise Fail('no GLSLPROGRAM')
    return new, n

if __name__ == '__main__':
    if sys.argv[1] == '--inplace':
        files = [l.rstrip('\n') for l in open(sys.argv[2], encoding='utf-8') if l.strip()]
        done, bad, left = {}, [], []
        for f in files:
            try: done[f] = convert_file(open(f, encoding='utf-8').read())[0]
            except Skip as e: left.append('%s: %s' % (f, e))
            except Fail as e: bad.append('%s: %s' % (f, e))
        if bad:
            print('\n'.join(bad)); print('%d of %d shaders cannot be converted; nothing was changed' % (len(bad), len(files))); sys.exit(1)
        for f, text in done.items(): open(f, 'w', encoding='utf-8').write(text)
        if left: print('\n'.join(left))
        print('%d shaders converted to HLSL' % len(done) + (', %d left as GLSL' % len(left) if left else ''))
    elif sys.argv[1] == '--check':
        bad = left = 0
        for f in sys.argv[2:]:
            try: convert_file(open(f, encoding='utf-8').read())
            except Skip as e: left += 1; print('LEFT %s: %s' % (f, e))
            except Fail as e: bad += 1; print('FAIL %s: %s' % (f, e))
        print('%d of %d failed' % (bad, len(sys.argv) - 2) + (', %d left as GLSL' % left if left else ''))
    else:
        new, n = convert_file(open(sys.argv[1], encoding='utf-8').read())
        open(sys.argv[2], 'w', encoding='utf-8').write(new)
        print('%d programs' % n)
