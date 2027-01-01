import * as T from "three"
import { records, outputValues, markerLines, passage, progress, arrival, nameField, emailField, type Process } from "./records"

export type Pose = Process & {
  detail: number
  focus: number
  yaw: number
  pitch: number
  view: "home" | "login" | "register" | "setup"
  assembly: number
  scroll: number
}

const width = 4.12
const height = 3.68
const lateral = 4.1
const filterWidth = 1.94
const radius = 0.168
const rowY = (i: number) => 1.095 - i * 0.438
const ink = "#24272b"
const orange = "#ab3207"

// Обе таблицы лежат в плоскости XY. Данные проходят вдоль оси X.
// Кольца строят цельную пластину с полированными скруглениями на обеих кромках.
function plateGeometry(w: number, h: number, depth: number, bevel: number) {
  const pos: number[] = []
  const normals: number[] = []
  const indices: number[] = []
  const arc = 12
  const size = 4 * (arc + 1)
  const fillet = 6

  for (let k = 0; k <= 2 * fillet + 1; k++) {
    const back = k <= fillet
    const a = (k - fillet - (back ? 0 : 1)) * Math.PI / (2 * fillet)
    const r = radius - bevel * (1 - Math.cos(a))
    const z = (back ? -1 : 1) * (depth / 2 - bevel) + bevel * Math.sin(a)

    for (let corner = 0; corner < 4; corner++) {
      const x0 = (corner === 0 || corner === 3 ? 1 : -1) * (w / 2 - radius)
      const y0 = (corner < 2 ? 1 : -1) * (h / 2 - radius)

      for (let i = 0; i <= arc; i++) {
        const angle = (corner + i / arc) * Math.PI / 2
        const x = Math.cos(angle), y = Math.sin(angle)
        const n = pos.length / 3

        pos.push(x0 + x * r, y0 + y * r, z)
        normals.push(x * Math.cos(a), y * Math.cos(a), Math.sin(a))

        if (k) {
          const m = (n + 1) % size + k * size
          indices.push(n - size, m - size, n, n, m - size, m)
        }
      }
    }
  }

  const last = (fillet * 2 + 1) * size
  for (let i = 1; i < size - 1; i++) {
    indices.push(0, i + 1, i, last, last + i, last + i + 1)
  }

  const geo = new T.BufferGeometry()
  geo.setAttribute("position", new T.Float32BufferAttribute(pos, 3))
  geo.setAttribute("normal", new T.Float32BufferAttribute(normals, 3))
  geo.setIndex(indices)
  return geo
}

// Отражения студийных источников вычисляются по направлению луча.
// Для плоских параллельных граней длина пути в материале известна аналитически.
const vertex = `
  varying vec3 p;
  varying vec3 N;
  varying vec3 world;
  void main() {
    p = position;
    N = normalize(mat3(modelMatrix) * normal);
    world = (modelMatrix * vec4(position, 1.)).xyz;
    gl_Position = projectionMatrix * viewMatrix * vec4(world, 1.);
  }`

const optical = `
  uniform vec2 halfSize;
  uniform float kind;
  uniform float thickness;
  uniform float density;
  uniform float visibility;
  uniform float pulse;
  uniform float scan;
  uniform float activeRow;
  uniform float bands[6];
  varying vec3 p;
  varying vec3 N;
  varying vec3 world;

  float band(float a, float b, float s, float x){
    return smoothstep(a-s,a+s,x) * (1. - smoothstep(b-s,b+s,x));
  }

  float softbox(vec3 r){
    float t = r.y * .72 + r.x * .60 + r.z * .37;
    float f = .15 + .46 * (r.y + .5);
    f += band(.28, .92, .08, t) * .68;
    f += band(-.84,-.63,.02,t) * 1.4;
    f += band(-.56,-.535,.008,t);
    f *= 1. - band(-.35, -.15, .02, r.z) * .93;
    return max(.015,f);
  }

  void main(){
    vec3 n = normalize(N);
    vec3 v = normalize(vec3(viewMatrix[0][2],viewMatrix[1][2],viewMatrix[2][2]));
    vec3 r = reflect(-v,n);
    float incidence = abs(dot(n,v));
    float F = .04 + .96 * pow(1. - min(1., incidence), 5.);
    vec3 ray = refract(-v,n,1./1.49);
    float path = thickness/max(.05,abs(ray.z));
    vec2 q = abs(p.xy) - halfSize + .168;
    float dist = .168 - (length(max(q,0.)) + min(max(q.x,q.y),0.));
    float aa = max(fwidth(dist)*.65,.001);
    float edge = 1.-smoothstep(.0,.045,dist);
    float face = abs(n.z);
    float side = 1.-face;
    float along = world.y + .34 * world.x - .25 * world.z;
    float top = smoothstep(-1.85, 1.9, p.y);
    float strip = band(-.85,.86,.27,along+.58*r.x);
    float env = softbox(r) + .25*strip;
    float ridge = band(.026, .039, aa, dist) + band(.062, .069, aa, dist);
    float line = band(.045,.054,aa,dist);
    float sheen = band(-1.62,-.28,.6,p.x*.8+p.y*.47+r.z*1.3);
    vec3 cool = vec3(.82,.89,.97);
    vec3 c = mix(vec3(.29,.335,.37),vec3(.895,.93,.97),top);
    c += .18*strip + .22*sheen;
    float alpha = density + .075*sheen + .1*top;
    vec3 rim = mix(vec3(.055,.078,.099), cool, .1+.66*top);
    float lip = max(edge, smoothstep(.0,.06,side));
    vec3 metal = vec3(0.);
    if (lip > .0) {
    float y = p.y+.12*p.x + r.y*.46;
    float z = p.z/thickness+.5;
    float dark = band(.14,.33,.06,z) + band(.72,.79,.05,z);
    float white = band(.37,.47,.03,z) + band(.825,.94,.045,z);
    float bounce = band(.58,1.58,.44,y)+band(-1.65,-1.23,.18,y);
    metal = vec3(.043,.058,.08) + cool * (.56*top+.17*strip+.6*bounce);
    metal *= (1.-.81*dark);
    metal += .75 * white + band(.935,1.,.04,n.y)*.55;
    float glint = band(.09,.31,.11,face)+band(.83,.988,.05,face);
    vec3 bevel = mix(vec3(.025,.038,.045),cool,clamp(env*.43,0.,1.));
    bevel *= .26+.46*top;
    bevel += vec3(glint * (1.22+.35*strip));
    metal = mix(metal,bevel, smoothstep(.001,.12,face));
    float edgeLight = .8 * band(.62,1.39,.11,p.y-p.x*.18-r.z*.3) + .38 * band(-1.32,-1.13,.14,p.y-r.x*.6);
    metal *= .29 + edgeLight + .49*top;
    metal += vec3(.70,.78,.85)*(.27+.67*top)*white;
    metal += vec3(.6,.65,.7) * glint;
    if (kind > 1.5) {
      metal = mix(vec3(.36,.009,.0001),vec3(1.,.077,.0001),clamp(.24+top*.68+white-dark*.42,0.,1.));
      metal += vec3(1.,.28,.027)*(.31*bounce+glint+.5*white);
      metal += vec3(.6,.65,.38)*pow(glint,4.)*max(0.,n.y);
    } else if (kind > .5) {
      metal *= .24 + .41*top;
      metal += .68*glint;
    }
    float specular = band(1.34,1.55,.085,p.y+.13*p.x+r.z*.4);
    metal += vec3(.195,.146,.119)*specular + .085*glint;
    metal = mix(metal,metal*(.35+.32*white+.225*glint),smoothstep(.85,1.,n.y));
    }
    float coreBounce = exp(-1.15 * abs(world.z));
    float innerShade = smoothstep(.38,1.63,p.x+.21*p.y);
    float panelShadow = (1.-top)*.18 + (1.-innerShade)*.07;
    if(kind < .5){
      c *= exp(-vec3(.38,.23,.14)*path);
      c *= 1.-panelShadow;
      c += coreBounce*vec3(.24,.021,.002);
      c += .19*band(.55,1.1,.18,p.x*.8-p.y+r.x);
      c += F*env*.38;
      c = mix(c,rim,.52*ridge);
      c += .55*line;
      alpha += .33*ridge + .15*line;
    }
    c = mix(c, metal, lip);
    alpha = mix(min(1.,alpha),.99,lip);
    // Световой след движется вдоль канала вместе со строкой.
    float row = (1.095-p.y)/.438;
    int index = int(clamp(floor(row+.5),0.,5.));
    float distanceY = abs(row-float(index));
    float bandWeight = 1.-smoothstep(.37,.5,distanceY);
    float signal = bandWeight*bands[index];
    if (density > .8 && kind < .5) {
      c = mix(vec3(.82,.86,.89), vec3(.996,.998,1.), .25+.63*top+.12*sheen);
      c = mix(c,vec3(1.,.61,.39),signal*.8);
      c = mix(c,metal,lip);
    } else if (kind > .5) {
      // Оптический узел. Координата импульса общая с обоими участками шины.
      float pos = .5 + world.x / ${((lateral - width / 2) * 2).toFixed(4)};
      float behind = scan - pos;
      float head = exp(-475.*behind*behind);
      float trail = smoothstep(-.03,.0,behind)*(1.-smoothstep(.0,.27,behind));
      float lane = step(0., activeRow) * (1.-smoothstep(.15,.43,distanceY)) * (1.-step(.5,abs(row-activeRow)));
      float emitter = lane*(head+trail*.6);
      float vertical = .5+.5*cos(p.x*96.);
      float stripe = .5+.5*cos(p.x*48.);
      float filaments = pow(vertical,5.)*.32+pow(stripe,5.)*.12;
      if (kind > 1.5) {
        vec3 gel = mix(vec3(.36,.012,.001),vec3(.99,.112,.002),vertical);
        gel *= .38+.66*top+.28*band(-.56,.63,.24,p.y-.36*p.x);
        gel += vec3(.91,.34,.052)*filaments;
        gel += vec3(.49,.185,.022)*exp(-5.*abs(p.x));
        gel += vec3(.63,.14,.018)*pulse;
        gel += vec3(.56,.29,.14)*ridge;
        gel += vec3(.26,.12,.04)*band(1.42,1.66,.08,p.y+p.x*.18);
        gel *= 1.-.53*band(.001,.019,.009,abs(abs(p.y)-1.34));
        c = mix(gel,metal,lip);
      } else {
        float x = abs(p.x);
        vec3 frame = cool*(.18+.65*top+.21*strip);
        frame *= .85+.044*sin(p.y*122.)+.08*sin(p.x*117.);
        frame *= 1.-.94*band(.69,.78,.008,x);
        frame += .59*band(.8,.84,.013,x);
        frame *= 1.-.76*band(.86,.95,.02,x);
        frame += vec3(.47,.1,.02)*(1.-smoothstep(.42,.8,x));
        c = mix(frame,metal,lip);
      }
      float notch = 1.-smoothstep(.04,.1,distanceY);
      c *= 1.-.56*notch*step(.74,abs(p.x))*step(abs(row-2.5),2.6);
      c += vec3(1.,.49,.14)*emitter + vec3(1.,.92,.68)*emitter*notch;
      alpha = .99;
    }
    gl_FragColor = vec4(c,alpha*visibility);
    #include <colorspace_fragment>
  }`

function texture(draw: (ctx: CanvasRenderingContext2D) => void) {
  const canvas = document.createElement("canvas")
  canvas.width = 1024
  canvas.height = Math.round(canvas.width * height / width)
  const context = canvas.getContext("2d")!
  context.scale(canvas.width / width, canvas.width / width)
  context.translate(width / 2, height / 2)
  draw(context)
  const map = new T.CanvasTexture(canvas)
  map.colorSpace = T.SRGBColorSpace
  map.anisotropy = 4
  return map
}

// Координаты печати совпадают с направляющими и строками демонстрации.
function imprint(mode: "source" | "result" | "grid", count: number, fields: number) {
  return texture(ctx => {
    if (mode === "grid") {
      const step = .112
      const length = Math.floor((width * .5 - .17) / step)
      const rows = Math.floor((height * .5 - .16) / step)
      ctx.fillStyle = "#40434668"

      for (let y = -rows; y <= rows; y++) {
        for (let x = -length; x <= length; x++) {
          const d = .019
          ctx.fillRect(x*step-d/2,y*step-d/2,d,d)
        }
      }

      ctx.strokeStyle = "#fafbffbc"
      ctx.lineWidth = .009
      ctx.beginPath()
      ctx.roundRect(-width/2+.102,-height/2+.102,width-.204,height-.204,.088)
      ctx.stroke()
      return
    }

    const input = mode === "source"
    const pen = (x1: number, y1: number, x2: number, y2: number, color: string, thickness = .009) => {
      ctx.fillStyle = color
      ctx.fillRect(x1,y1,x2-x1 || thickness,y2-y1 || thickness)
    }

    const xName = -1.50
    const xEmail = .19
    const first = -1.32
    const last = first + records.length * .438
    const divider = "#83909b88"

    for (let i = 0; i <= records.length; i++) {
      const y = first + i * .438
      pen(-1.91, y, 1.91, y, divider)
    }

    for (const x of [-1.57, .11]) pen(x, first, x, last, divider)

    ctx.fillStyle = input ? ink : orange
    ctx.font = "700 .208px Onest"
    ctx.fillText(input ? "Вход" : "Выход", -1.88, -1.475)
    ctx.fillStyle = ink
    ctx.font = "550 .157px Onest"
    ctx.fillText("Имя", -.88, -1.48)
    ctx.fillText("Эл. почта", .58, -1.48)

    // На обеих пластинах одинаковые колонки. Длинный маркер
    // переносится внутри своей ячейки без сокращения.
    records.forEach((row, i) => {
      const y = -rowY(i)
      const [name, email] = outputValues(i, fields)
      ctx.font = "500 .144px Mono"
      ctx.fillStyle = "#49515b"
      ctx.fillText(row.id, -1.852, y + .048)

      function cell(x: number, span: number, field: number, original: string, value: string) {
        if (input || !(fields & field)) {
          ctx.fillStyle = ink
          ctx.font = field === nameField ? "600 .203px Onest" : "550 .153px Mono"
          ctx.fillText(original, x, y + .062, span)
          return
        }

        if (i >= count) {
          pen(x, y, x + .24, y, "#8f969c", .018)
          return
        }

        const [type, identifier] = markerLines(value)
        ctx.fillStyle = orange
        ctx.font = "550 .16px Mono"
        ctx.fillText(type, x, y - .034, span)
        ctx.fillText(identifier, x, y + .142, span)
      }

      cell(xName, 1.55, nameField, row.name, name)
      cell(xEmail, 1.72, emailField, row.email, email)
    })

    for (let i = 0; i < 36; i++) {
      const x = -.98 + i * .08
      pen(x, 1.50, x, 1.50 + (i % 5 === 0 ? .12 : .057), ink, .011)
    }
    ctx.font = "550 .132px Mono"
    ctx.fillStyle = input ? ink : orange
    ctx.fillText("P1 / 06", -1.85, 1.60)
  })
}

// Общая тень и отдельные мягкие тени от нижних граней на матовой поверхности.
function shadowTexture() {
  const canvas = document.createElement("canvas")
  canvas.width = canvas.height = 512
  const ctx = canvas.getContext("2d")!
  const spot = (x: number,y: number,w: number,h: number,color: string) => {
    ctx.save()
    ctx.translate(x,y)
    ctx.scale(w,h)
    const gradient = ctx.createRadialGradient(0,0,0,0,0,1)
    gradient.addColorStop(0,color)
    gradient.addColorStop(.38,color + "aa")
    gradient.addColorStop(1,color+"00")
    ctx.fillStyle = gradient
    ctx.fillRect(-1,-1,2,2)
    ctx.restore()
  }

  ctx.globalAlpha = .23
  for (const x of [126,386]) {
    spot(x,252,95,96,"#56616e")
    spot(x,251,68,31,"#414e5c")
  }
  ctx.globalAlpha = .28
  spot(256,249,56,112,"#485460")
  spot(256,251,32,55,"#ff6d27")
  const map = new T.CanvasTexture(canvas)
  map.colorSpace = T.SRGBColorSpace
  return map
}


// Контуры повторяют три части знака из шапки. Независимые слои имеют
// фаски и собственную толщину, поэтому профиль виден при повороте.
function identitySolid(points: number[][], depth: number) {
  const shape = new T.Shape()
  const corners = points.map(([x, y]) => new T.Vector2((x - 19)*.14, (18 - y)*.14))

  corners.forEach((point, index) => {
    const next = corners[(index + 1) % corners.length]
    const prev = corners[(index + corners.length - 1) % corners.length]
    const a = point.clone().lerp(prev, .085 / point.distanceTo(prev))
    const b = point.clone().lerp(next, .085 / point.distanceTo(next))

    if (!index) shape.moveTo(a.x, a.y)
    else shape.lineTo(a.x, a.y)
    shape.quadraticCurveTo(point.x, point.y, b.x, b.y)
  })
  shape.closePath()

  return new T.ExtrudeGeometry(shape, {
    depth,
    bevelEnabled:true,
    bevelSegments:5,
    bevelSize:.024,
    bevelThickness:.024,
    curveSegments:8,
  })
}

const identityMaterial = `
  uniform float finish;
  uniform float light;
  varying vec3 p;
  varying vec3 N;
  varying vec3 world;

  void main() {
    vec3 n=normalize(N);
    vec3 v=normalize(vec3(viewMatrix[0][2],viewMatrix[1][2],viewMatrix[2][2]));
    vec3 r=reflect(-v,n);
    float face=smoothstep(.988,1.,n.z);
    float rim=1.-abs(n.z);
    float bevel=4.*rim*(1.-rim);
    float t=.7*p.x+.42*p.y-.25*p.z+.6*r.x+light;
    float strip=1.-smoothstep(.0,.56,abs(t-.4));
    float bounce=smoothstep(-1.6,2.,p.y);
    float edgeLight=pow(abs(dot(r,normalize(vec3(.54,.77,-.32)))),8.);
    float specular=pow(abs(dot(r,normalize(vec3(-.31,.45,.82)))),9.);
    float brushed=fract(sin(dot(floor(p.xy*580.),vec2(12.49,78.23)))*1234.23);
    float key=.043+smoothstep(-2.,1.4,-t)*.17+.095*strip+.007*brushed;
    float soft=clamp(.19+.8*bounce+.57*strip+.8*specular,0.,1.6);
    float side=.032+.28*soft+.5*edgeLight+specular;
    side*=.76+.14*sin(p.z*58.)+.21*p.y;
    vec3 silver=vec3(.86,.91,.98);
    vec3 c=mix(silver*side,silver*key*key,face);
    if(finish>1.5){
      c=mix(silver*side,silver*(.19+.44*bounce+.19*strip+.02*brushed),face);
    }else if(finish>.5){
      vec3 orange=vec3(.98,.096,.003);
      float depth=.56+.2*cos(p.z*74.)+.34*soft;
      c=orange*mix(depth,.61+.45*bounce+.26*strip,face);
      c+=vec3(.32,.08,.008)*smoothstep(-1.,1.,t);
      c+=vec3(.05,.024,.015)*pow(max(0.,cos(p.x*64.-p.y*31.)),7.)*face;
      c+=vec3(.9,.19,.007)*(1.-face)*specular;
      silver=vec3(1.,.51,.20);
    }
    c+=silver*bevel*(.14+.27*soft+edgeLight+.36*strip);
    c+=vec3(1.,.25,.04)*.18*(1.-face)*max(0.,n.x);
    gl_FragColor=vec4(c,1.);
    #include <colorspace_fragment>
  }`

function identityScene() {
  const scene = new T.Scene()
  const light = {value:0}
  const camera = new T.OrthographicCamera(-4,4,4,-4,.1,65)
  const outlines = [
    [[.8,33],[15.4,3],[22.6,3],[8,33]],
    [[12.2,33],[24.7,7.3],[28.35,14.85],[19.5,33]],
    [[23.7,33],[30.45,19.1],[37.2,33]],
  ]
  const parts = outlines.flatMap((points, index) =>
    [.25,.13,.28].map((depth, layer) => {
      const finish = {value:0}
      const material = new T.ShaderMaterial({
        uniforms:{light,finish}, vertexShader:vertex, fragmentShader:identityMaterial,
      })
      const mesh = new T.Mesh(identitySolid(points,depth),material)
      scene.add(mesh)
      return { mesh, index, layer, finish }
    })
  )

  const shadow = new T.Mesh(
    new T.PlaneGeometry(10,7),
    new T.ShaderMaterial({
      depthWrite:false,
      transparent:true,
      vertexShader:`
        varying vec2 coord;
        void main(){
          coord=uv;
          gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);
        }`,
      fragmentShader:`
        varying vec2 coord;
        void main(){
          vec2 offset=coord-.5;
          float shade=exp(-19.*offset.x*offset.x-48.*offset.y*offset.y);
          float feet=exp(-340.*offset.y*offset.y)*(1.-smoothstep(.19,.29,abs(offset.x)));
          vec3 tone=mix(vec3(.10,.135,.18),vec3(.95,.085,.003),smoothstep(.07,.31,offset.x));
          gl_FragColor=vec4(tone,(.32*shade+.32*feet)*(1.-smoothstep(.26,.36,abs(offset.x))));
          #include <colorspace_fragment>
        }`,
    }),
  )
  shadow.rotation.x = -Math.PI/2
  shadow.position.y = -2.29
  scene.add(shadow)

  function draw(renderer: T.WebGLRenderer, state: Pose, ratio: number) {
    const setup = state.view === "setup"
    const register = state.view === "register" || setup
    const size = Math.max(7.5, 6.35 * ratio)
    const remaining = 1 - state.assembly
    const azimuth = (setup ? .12 : register ? .48 : -.43) + state.yaw + remaining*.21
    camera.left = -size/2
    camera.right = size/2
    camera.top = size/(ratio*2)
    camera.bottom = -camera.top
    camera.position.setFromSphericalCoords(21,Math.PI/2-.24-state.pitch,azimuth)
    camera.lookAt(0,0,0)
    camera.position.y -= .19
    camera.updateProjectionMatrix()
    light.value = remaining * 2.45

    for (const {mesh, index, layer, finish} of parts) {
      const separation = register ? remaining : 0
      mesh.position.x = (index-1)*separation*.57
      mesh.position.y = separation*(2-index)*.36
      mesh.position.z = [-.43,-.11,.09][layer] + (layer-1)*separation*.78
      const accent = index === (setup ? 0 : register ? 1 : 2)
      finish.value = register || layer===0 ? 2 : 0
      if (accent || layer===1) finish.value = 1
    }

    renderer.render(scene,camera)
  }

  function dispose() {
    for (const { mesh } of parts) {
      mesh.geometry.dispose()
      mesh.material.dispose()
    }
    shadow.material.dispose()
    shadow.geometry.dispose()
  }

  return {draw,dispose}
}

export function createInstallation(canvas: HTMLCanvasElement, context: WebGL2RenderingContext) {
  const renderer = new T.WebGLRenderer({ canvas, context, alpha:true })
  const camera = new T.OrthographicCamera(-5,5,4,-4,.1,65)
  const scene = new T.Scene()
  const pulse = { value: 0 }
  const scan = { value: 0 }
  const activeRow = { value: -1 }
  const reveal = { value: records.length }
  const visibility = { value: 1 }
  const imprints: {material: T.MeshBasicMaterial, opacity: number}[] = []
  const surfaces: {group:T.Group, graphic?: string, weights:Float32Array}[] = []
  const maps = new Map<string,T.Texture>()
  const materials = new Set<T.Material>()
  const geometries = new Set<T.BufferGeometry>()
  let fields = nameField | emailField

  const add = <M extends T.Material>(geo: T.BufferGeometry, mat: M, order: number, root: T.Object3D = scene) => {
    const mesh = new T.Mesh(geo,mat)
    materials.add(mat)
    geometries.add(geo)
    mesh.renderOrder = order
    root.add(mesh)
    return mesh
  }
  const getMap = (mode: Parameters<typeof imprint>[0], n = 0) => {
    const id = mode+n
    if (!maps.has(id)) maps.set(id,imprint(mode,n,fields))
    return maps.get(id)!
  }

  const shadow = shadowTexture()
  maps.set("shadow",shadow)
  const ground = new T.Group()
  ground.renderOrder = -1000
  scene.add(ground)
  const base = add(new T.PlaneGeometry(16.5,13.47),new T.ShaderMaterial({
    transparent:true, depthWrite:false, uniforms:{shadow:{value:shadow},visibility},
    vertexShader:`
      varying vec2 coords;
      varying vec2 ndc;
      void main(){
        gl_Position = projectionMatrix * modelViewMatrix * vec4(position,1.);
        coords = uv;
        ndc = gl_Position.xy/gl_Position.w;
      }`,
    fragmentShader:`
      uniform sampler2D shadow;
      uniform float visibility;
      varying vec2 coords;
      varying vec2 ndc;
      void main(){
        gl_FragColor = texture2D(shadow,coords);
        gl_FragColor.a *= visibility*(1.-smoothstep(.76,1.,max(abs(ndc.x),abs(ndc.y))));
        #include <colorspace_fragment>
      }`
  }),0,ground)
  base.rotation.x = -Math.PI/2
  base.position.set(0,-2.245,0)

  const printPlane = new T.PlaneGeometry(width,height)
  function plate(x: number, z: number, thickness: number, kind: number, density: number,
                 graphic?: Parameters<typeof imprint>[0], w = width, h = height) {
    const group = new T.Group()
    group.position.set(x,0,z)
    group.renderOrder = z*100
    scene.add(group)
    const weights=new Float32Array(records.length)
    surfaces.push({group,graphic,weights})
    const halfSize = new T.Vector2(w/2,h/2)
    const casing = new T.ShaderMaterial({
      vertexShader:vertex, fragmentShader:optical,
      uniforms: {
        halfSize:{value:halfSize}, thickness:{value:thickness}, kind:{value:kind},
        density:{value:density}, pulse, scan, activeRow, bands:{value:weights},
        visibility: graphic === "result" ? {value:1} : visibility,
      },
      transparent:true, depthWrite:false,
    })
    const body = plateGeometry(halfSize.x*2,halfSize.y*2,thickness,Math.min(.039,thickness*.235))
    const shell = add(body,casing,0,group)
    shell.name = "plate-"+z

    if (graphic) {
      const printed = add(printPlane,new T.MeshBasicMaterial({
        map:getMap(graphic, graphic === "result" || graphic === "source" ? records.length : 0), transparent:true, depthWrite:false,
        opacity:graphic==="grid"?.76:1,
      }),1,group)
      printed.position.z = thickness/2+.001
      if (graphic !== "result") imprints.push({material:printed.material, opacity:printed.material.opacity})
      return printed.material
    }
  }

  // Пластины не развёрнуты относительно друг друга. Вся сборка
  // видна через одну ортографическую камеру с общей вертикалью.
  for (const x of [-lateral, lateral]) {
    plate(x,-.56,.14,0,.29)
    plate(x,-.32,.105,0,.3,"grid")
    plate(x,-.15,.095,0,.42)
  }
  plate(-lateral,0,.184,0,.98,"source")
  const output = plate(lateral,0,.184,0,.98,"result")!
  // Две неизменные текстуры позволяют открыть строку на выходе
  // без перерисовки холста и загрузки новой текстуры в каждом такте.
  const pending = { value:getMap("result",0) }
  output.onBeforeCompile = shader => {
    shader.uniforms.pending = pending
    shader.uniforms.reveal = reveal
    shader.fragmentShader = `
      uniform sampler2D pending;
      uniform float reveal;
    ` + shader.fragmentShader.replace("#include <map_fragment>", `
      vec2 uv = vMapUv;
      float row = (1.32 + (.5-uv.y)*3.68)/.438;
      float cells = step(.0,row)*(1.-step(6.,row));
      float sweep = smoothstep(.0,.14,reveal-floor(row)-.86*uv.x);
      float shown = mix(1.,sweep,cells);
      if (row < 0.) shown = 1.;
      diffuseColor *= mix(texture2D(pending,uv),texture2D(map,uv),shown);
    `)
  }
  plate(0,-.52,.46,1,.98,undefined,filterWidth,3.8)
  plate(0,-.128,.33,1,.98,undefined,filterWidth,3.96)
  plate(0,.134,.21,2,.98,undefined,1.43,4.16)
  plate(0,.31,.16,2,.98,undefined,.94,4.24)

  // Места подключения совпадают с центрами строк при любом повороте камеры.
  function connect(input: boolean, index: number) {
    const sign = input ? -1 : 1
    const y = rowY(index)
    const edge = new T.Vector3(sign * (lateral - width / 2), y, 0)
    const port = new T.Vector3(sign * filterWidth / 2, y, 0)
    const path = input ? new T.LineCurve3(edge, port) : new T.LineCurve3(port, edge)

    const segment = .5 - filterWidth / (4 * (lateral - width / 2))
    const material = new T.ShaderMaterial({
      transparent:true,
      depthWrite:false,
      uniforms:{
        activeRow, scan, visibility,
        lane:{ value:index },
        start:{ value:input ? 0 : 1 - segment },
        segment:{ value:segment },
        tint:{ value:new T.Color(input ? 0x323d49 : 0xff510b) },
      },
      vertexShader:`
        uniform float visibility, activeRow, lane, scan, start, segment;
        varying vec2 coord;
        void main(){
          coord = uv;
          float d = scan-(start+segment*coord.x);
          float head = exp(-800.*d*d) * (1.-step(.5,abs(activeRow-lane)));
          vec3 pos = position + normal * head * .047;
          gl_Position = projectionMatrix * modelViewMatrix * vec4(pos,1.);
        }`,
      fragmentShader:`
        varying vec2 coord;
        uniform vec3 tint;
        uniform float visibility, activeRow, lane, scan, start, segment;
        void main(){
          float t = scan-(start+segment*coord.x);
          float selected = 1.-step(.5,abs(activeRow-lane));
          float head = exp(-1100.*t*t) * selected;
          float tail = smoothstep(-.03,0.,t)*(1.-smoothstep(.0,.19,t))*selected;
          float shine = head + tail;
          vec3 color = mix(tint,vec3(1.,.13,.003),head);
          color += vec3(.33,.09,.01)*head;
          float opacity = .2+selected*.16+shine*.64;
          gl_FragColor = vec4(color,visibility*min(1.,opacity));
          #include <colorspace_fragment>
        }`,
    })
    const lane = add(new T.TubeGeometry(path,24,.019,8,false),material,180)
    lane.name = (input ? "input-" : "output-") + index
  }

  for (let i=0; i<records.length; i++) {
    connect(true,i)
    connect(false,i)
  }

  let identity: ReturnType<typeof identityScene> | undefined
  let ratio = 1
  function resize(w:number,h:number) {
    if (!w || !h) return
    const budget = Math.sqrt(1420000/(w*h))
    renderer.setPixelRatio(Math.min(2,budget,Math.max(1.45,window.devicePixelRatio)))
    renderer.setSize(w,h,false)
    ratio = w/h
  }

  function draw(state: Pose) {
    if (state.view !== "home") {
      identity ??= identityScene()
      identity.draw(renderer, state, ratio)
      return
    }

    const { detail, yaw, pitch, scroll, focus } = state
    const { row } = progress(state)
    const azimuth = yaw
    const elevation = (.22 - detail*.075 - scroll*.035) * (1 - focus) + pitch
    const zoomPadding = Math.abs(yaw)*1.3 + Math.abs(pitch)*1.4
    const size = T.MathUtils.lerp(
      Math.max(12.94, (5.82 - detail * .24) * ratio),
      Math.max(4.5, 4.12 * ratio) + zoomPadding,
      focus,
    )
    scene.scale.y = T.MathUtils.lerp(1.15, 1, focus)
    camera.left = -size/2
    camera.right = size/2
    camera.top = size/(ratio*2)
    camera.bottom = -camera.top
    camera.updateProjectionMatrix()
    camera.position.setFromSphericalCoords(21,Math.PI/2-elevation,azimuth)
    camera.lookAt(0,0,0)
    camera.position.x += lateral * focus
    camera.position.y -= .12 * (1 - focus)

    // На крупном плане оставляем в кадре только выходную пластину.
    visibility.value = 1 - T.MathUtils.smoothstep(focus, .04, .72)
    base.visible = visibility.value > 0
    for (const { material, opacity } of imprints) {
      material.opacity = opacity * visibility.value
    }

    if (fields!==state.fields) {
      fields=state.fields
      // Оставляем в памяти только выбранную комбинацию столбцов.
      for (const [key,map] of maps) {
        if (key.startsWith("result")) {
          map.dispose()
          maps.delete(key)
        }
      }
      pending.value = getMap("result", 0)
      output.map = getMap("result", records.length)
    }

    const phase = state.position - row
    const moving = !!fields && state.position < records.length
    const ramp = T.MathUtils.smoothstep
    const travel = passage(state, row)
    activeRow.value = moving ? row : -1
    scan.value = travel
    pulse.value = moving ? Math.exp(-65 * (travel - .5) ** 2) : 0
    reveal.value = state.flow === "loop"
      ? records.length
      : row + ramp(phase, arrival, arrival + .095)

    for (const {group,graphic,weights} of surfaces) {
      group.visible = graphic === "result" || visibility.value > 0
      weights.fill(0)
      if (!moving) continue

      if (graphic === "source") {
        weights[row] = .86 * ramp(phase,0,.055) * (1 - ramp(phase,.48,.8))
      }
      if (graphic === "result") {
        weights[row] = .92 * ramp(phase,.69,arrival) * (1 - ramp(phase,.945,1))
      }
    }
    renderer.render(scene,camera)
  }

  function dispose() {
    identity?.dispose()
    geometries.forEach(item=>item.dispose())
    materials.forEach(item=>item.dispose())
    maps.forEach(item=>item.dispose())
    renderer.dispose()
  }
  return { resize, draw, dispose }
}
