import { Html, OrbitControls, RoundedBox } from '@react-three/drei'
import { Canvas, useFrame, useThree } from '@react-three/fiber'
import { useEffect, useMemo, useRef, useState } from 'react'
import * as THREE from 'three'
import { type Arm, type Lab, colorOf, labTime, type Station, type Tube } from './api'

// Where things stand. The order matches World.Places on the server, so distance there is distance here.
const order = ['in', 'scale', 'prep1', 'prep2', 'warm', 'test1', 'test2', 'out']
const X = (id: string) => -7.35 + Math.max(0, order.indexOf(id)) * 2.1
const side = (id: string) => (order.indexOf(id) % 2 === 0 ? -1 : 1) // which side of the rail
const reach = 2.05,
  deck = 0.62 // how far the arm reaches, and bench height

/** Places for tubes inside each station, in station coordinates. */
const slots: Record<string, (i: number) => [number, number, number]> = {
  in: (i) => [-0.62 + (i % 6) * 0.25, 0.2, -0.36 + (Math.floor(i / 6) % 4) * 0.25],
  out: (i) => [-0.62 + (i % 6) * 0.25, 0.2, -0.36 + (Math.floor(i / 6) % 4) * 0.25],
  scale: () => [0, 0.36, 0],
  prep: () => [0, 0.46, 0],
  warm: (i) => [-0.42 + (i % 4) * 0.28, 0.2, i < 4 ? -0.16 : 0.16],
  tester: (i) => [-0.42 + i * 0.28, 0.24, 0.42],
}
const slotOf = (s: string, i: number) => (slots[s] ?? slots[s.replace(/\d$/, '')] ?? slots.tester)(i)

export default function Floor({ lab, picked, onPick }: { lab: Lab; picked: string | null; onPick: (id: string | null) => void }) {
  const live = useRef(lab)
  live.current = lab
  const [ready, setReady] = useState(false) // labels need the canvas to exist before they can attach to it
  const at = useMemo(() => {
    const m: Record<string, Tube[]> = {}
    for (const t of [...lab.tubes].sort((a, b) => (a.phase === 'running' ? -1 : 0) - (b.phase === 'running' ? -1 : 0) || a.since - b.since))
      if (t.phase !== 'moving') (m[t.at] ??= []).push(t)
    return m
  }, [lab.tubes])

  return (
    <Canvas
      shadows
      flat
      dpr={[1, 1.75]}
      camera={{ position: [0, 9, 14], fov: 34 }}
      onCreated={() => setReady(true)}
      onPointerMissed={() => onPick(null)}
      aria-label="Live view of the lab floor"
    >
      <FitWidth />
      <color attach="background" args={['#e4eae7']} />
      <fog attach="fog" args={['#e4eae7', 24, 46]} />
      <hemisphereLight args={['#ffffff', '#c9d6cf', 1.9]} />
      <directionalLight
        position={[5, 11, 6]}
        intensity={2.3}
        castShadow
        shadow-mapSize={[2048, 2048]}
        shadow-camera-left={-11}
        shadow-camera-right={11}
        shadow-camera-top={8}
        shadow-camera-bottom={-8}
        shadow-bias={-0.0004}
      />
      <mesh rotation-x={-Math.PI / 2} receiveShadow>
        <planeGeometry args={[60, 40]} />
        <meshStandardMaterial color="#dbe3df" roughness={0.95} />
      </mesh>

      <mesh position={[0, 0.07, 0]} receiveShadow castShadow>
        <boxGeometry args={[16.6, 0.14, 0.62]} />
        <meshStandardMaterial color="#5c6f67" metalness={0.5} roughness={0.45} />
      </mesh>
      {[-0.2, 0.2].map((z) => (
        <mesh key={z} position={[0, 0.16, z]}>
          <boxGeometry args={[16.6, 0.05, 0.07]} />
          <meshStandardMaterial color="#c9d3ce" metalness={0.8} roughness={0.25} />
        </mesh>
      ))}

      {ready && (
        <>
          <Rack id="in" title="Waiting" count={at.in?.length ?? 0} />
          <Rack id="out" title="Finished" count={lab.finished} />
          {lab.stations.map((s) => (
            <Place key={s.id} s={s} tubes={at[s.id] ?? []} live={live} picked={picked === s.id} onPick={() => onPick(s.id)} />
          ))}
        </>
      )}
      {Object.entries(at).flatMap(([place, tubes]) =>
        tubes.slice(0, place === 'in' ? 24 : 8).map((t, i) => {
          if (place === 'floor') return <TubeShape key={t.id} tube={t} position={[X('warm') + 1 + i * 0.3, 0.06, 1.1]} lying />
          const [x, y, z] = slotOf(place, i)
          return <TubeShape key={t.id} tube={t} position={[X(place) + x, deck + y, side(place) * reach + z * side(place)]} />
        }),
      )}
      {Array.from({ length: Math.min(24, lab.finished) }, (_, i) => {
        const [x, y, z] = slotOf('out', i)
        return (
          <mesh key={i} position={[X('out') + x, deck + y, side('out') * reach + z]}>
            <cylinderGeometry args={[0.065, 0.065, 0.3, 12]} />
            <meshStandardMaterial color="#9db5aa" />
          </mesh>
        )
      })}
      <Robot live={live} />
      <OrbitControls enablePan={false} minDistance={7} maxDistance={30} minPolarAngle={0.35} maxPolarAngle={1.25} target={[0, 0.6, 0]} />
    </Canvas>
  )
}

/** Backs the camera away until both racks fit, whatever the shape of the window. */
function FitWidth() {
  const { camera, size } = useThree()
  useEffect(() => {
    const half = Math.tan(((camera as THREE.PerspectiveCamera).fov * Math.PI) / 360) * (size.width / size.height)
    camera.position.setLength(Math.max(13.5, 8.9 / half + 2.6))
    camera.updateProjectionMatrix()
  }, [camera, size.width, size.height])
  return null
}

/** Labels behind the rail float above the machine. In front of it they sit on the floor, so they never hide the arm. */
const labelAt = (id: string, above: number): [number, number, number] => (side(id) < 0 ? [0, deck + above, 0] : [0, 0.05, 1.25])

const Bench = ({ w = 1.75, d = 1.45 }) => (
  <RoundedBox args={[w, deck, d]} radius={0.06} position={[0, deck / 2, 0]} castShadow receiveShadow>
    <meshStandardMaterial color="#f5f8f6" roughness={0.6} />
  </RoundedBox>
)

function Rack({ id, title, count }: { id: string; title: string; count: number }) {
  return (
    <group position={[X(id), 0, side(id) * reach]}>
      <Bench />
      <RoundedBox args={[1.62, 0.2, 1.12]} radius={0.04} position={[0, deck + 0.1, 0.02]} castShadow>
        <meshStandardMaterial color="#c3cec8" />
      </RoundedBox>
      <Html center position={labelAt(id, 1)} distanceFactor={13} zIndexRange={[5, 0]}>
        <div
          className={`rounded-full bg-ink px-3 py-1 text-[15px] font-medium whitespace-nowrap text-white select-none max-sm:px-2 max-sm:text-[13px] ${id === 'out' ? 'max-sm:-translate-x-4' : ''}`}
        >
          {title} <span className="digits">{count}</span>
        </div>
      </Html>
    </group>
  )
}

function TubeShape({ tube, position, lying }: { tube: Tube; position: [number, number, number]; lying?: boolean }) {
  return (
    <group position={position} rotation-z={lying ? Math.PI / 2 : 0}>
      <mesh castShadow>
        <cylinderGeometry args={[0.065, 0.065, 0.34, 14]} />
        <meshStandardMaterial color={colorOf(tube.recipe)} roughness={0.35} />
      </mesh>
      <mesh position={[0, 0.2, 0]}>
        <cylinderGeometry args={[0.078, 0.078, 0.09, 14]} />
        <meshStandardMaterial color={tube.urgent ? '#b3261e' : '#f5f8f6'} />
      </mesh>
    </group>
  )
}

function Place({
  s,
  tubes,
  live,
  picked,
  onPick,
}: {
  s: Station
  tubes: Tube[]
  live: React.RefObject<Lab>
  picked: boolean
  onPick: () => void
}) {
  const running = tubes.filter((t) => t.phase === 'running')
  const first = running[0]
  const bar = useRef<HTMLSpanElement>(null),
    spin = useRef<THREE.Group>(null),
    lamp = useRef<THREE.MeshStandardMaterial>(null)
  useFrame((_, dt) => {
    const l = live.current
    if (spin.current && first && l.running) spin.current.rotation.y += dt * 9
    if (bar.current && first)
      bar.current.style.width = `${Math.min(100, Math.max(0, ((labTime(l) - first.since) / (first.finishAt - first.since)) * 100))}%`
    if (lamp.current) lamp.current.emissiveIntensity = s.down ? 1.2 + Math.sin(performance.now() / 160) : first ? 1.4 : 0.5
  })
  const light = s.down ? '#e0392e' : first ? '#7fce4a' : '#8fa39a'
  return (
    <group
      position={[X(s.id), 0, side(s.id) * reach]}
      onClick={(e) => {
        e.stopPropagation()
        onPick()
      }}
      onPointerOver={() => {
        document.body.style.cursor = 'pointer'
      }}
      onPointerOut={() => {
        document.body.style.cursor = ''
      }}
    >
      <Bench />
      {picked && (
        <mesh position={[0, 0.02, 0]} rotation-x={-Math.PI / 2}>
          <ringGeometry args={[1.16, 1.26, 48]} />
          <meshBasicMaterial color="#1f3a9e" />
        </mesh>
      )}
      <group position={[0, deck, 0]} rotation-y={side(s.id) > 0 ? Math.PI : 0}>
        {s.kind === 'scale' && (
          <>
            <RoundedBox args={[0.95, 0.2, 0.85]} radius={0.04} position={[0, 0.1, 0]} castShadow>
              <meshStandardMaterial color="#dfe6e2" />
            </RoundedBox>
            <mesh position={[0, 0.215, 0]}>
              <cylinderGeometry args={[0.3, 0.3, 0.03, 32]} />
              <meshStandardMaterial color="#aebbb4" metalness={0.7} roughness={0.3} />
            </mesh>
            <mesh position={[0, 0.3, 0]}>
              <boxGeometry args={[0.92, 0.5, 0.82]} />
              <meshStandardMaterial color="#cfe3da" transparent opacity={0.16} />
            </mesh>
          </>
        )}
        {s.kind === 'prep' && (
          <>
            <RoundedBox args={[0.9, 0.28, 0.8]} radius={0.05} position={[0, 0.14, 0]} castShadow>
              <meshStandardMaterial color="#33453e" />
            </RoundedBox>
            <group ref={spin} position={[0, 0.3, 0]}>
              <mesh>
                <cylinderGeometry args={[0.24, 0.28, 0.07, 6]} />
                <meshStandardMaterial color="#cdd8d2" metalness={0.5} roughness={0.35} />
              </mesh>
            </group>
          </>
        )}
        {s.kind === 'warm' && (
          <>
            <RoundedBox args={[1.5, 0.08, 1]} radius={0.03} position={[0, 0.04, 0]}>
              <meshStandardMaterial color="#4a3a2c" />
            </RoundedBox>
            <mesh position={[0, 0.46, 0]}>
              <boxGeometry args={[1.5, 0.8, 1]} />
              <meshStandardMaterial
                color="#ffb765"
                transparent
                opacity={first ? 0.26 : 0.13}
                emissive="#ff9d3c"
                emissiveIntensity={first ? 0.35 : 0.08}
              />
            </mesh>
            <RoundedBox args={[1.56, 0.1, 1.06]} radius={0.03} position={[0, 0.9, 0]} castShadow>
              <meshStandardMaterial color="#f5f8f6" />
            </RoundedBox>
          </>
        )}
        {s.kind === 'tester' && (
          <>
            <RoundedBox args={[1.35, 1.25, 0.62]} radius={0.06} position={[0, 0.62, 0.34]} castShadow>
              <meshStandardMaterial color={s.down ? '#c9b3b0' : '#e9efec'} />
            </RoundedBox>
            <mesh position={[0, 0.82, 0.02]}>
              <boxGeometry args={[0.95, 0.5, 0.02]} />
              <meshStandardMaterial color="#16231f" />
            </mesh>
            <RoundedBox args={[1.35, 0.12, 0.42]} radius={0.03} position={[0, 0.06, -0.42]}>
              <meshStandardMaterial color="#b9c6bf" />
            </RoundedBox>
          </>
        )}
        <mesh position={[0.62, s.kind === 'tester' ? 1.3 : s.kind === 'warm' ? 1 : 0.06, s.kind === 'tester' ? 0.34 : -0.48]}>
          <sphereGeometry args={[0.065, 16, 16]} />
          <meshStandardMaterial ref={lamp} color={light} emissive={light} />
        </mesh>
      </group>
      <Html
        center
        position={labelAt(s.id, s.kind === 'tester' ? 1.85 : s.kind === 'warm' ? 1.5 : 1.15)}
        distanceFactor={13}
        zIndexRange={[5, 0]}
      >
        <button
          onClick={(e) => {
            e.stopPropagation()
            onPick()
          }}
          className={`min-w-28 rounded-xl px-3 py-1.5 text-left max-sm:min-w-0 max-sm:px-2 whitespace-nowrap select-none ${s.down ? 'bg-bad text-white' : 'bg-white/95 text-ink'} ${picked ? 'outline-2 outline-pen' : ''}`}
        >
          <span className="flex items-baseline justify-between gap-3 text-[15px] font-medium max-sm:text-[13px]">
            {s.name}
            <span className={`font-mono text-[13px] max-sm:hidden ${s.down ? 'text-white' : 'text-faint'}`}>
              {tubes.length}/{s.slots}
            </span>
          </span>
          {s.down ? (
            <span className="block text-[13px]">Broken</span>
          ) : (
            <span className="mt-1 block h-1.5 overflow-hidden rounded-full bg-ink/10">
              <span ref={bar} className="block h-full rounded-full bg-ok" style={{ width: first ? undefined : 0 }} />
            </span>
          )}
        </button>
      </Html>
    </group>
  )
}

const ease = (p: number) => (p <= 0 ? 0 : p >= 1 ? 1 : p * p * (3 - 2 * p))
const part = (p: number, a: number, b: number) => ease((p - a) / (b - a))
const mix = THREE.MathUtils.lerp

/** Where the hand is at a moment of a move: along the rail, which way it faces, how far out and how high. */
function pose(arm: Arm, t: number) {
  const high = 2.15,
    low = deck + 0.62,
    tucked = 1.15
  if (arm.tube === undefined || arm.tube === null)
    return { x: X(arm.at), yaw: (side(arm.at) * Math.PI) / 2, out: tucked + 0.2, y: high - 0.35, holding: false, grip: 1 }
  const p = Math.min(1, Math.max(0, (t - arm.start) / Math.max(0.001, arm.end - arm.start)))
  const there = arm.at === arm.from ? 0.02 : 0.3 // a short wait when it is already in place
  const go = part(p, 0, there),
    down1 = part(p, there, there + 0.09),
    up1 = part(p, there + 0.13, there + 0.22)
  const carry = part(p, there + 0.22, 0.82),
    down2 = part(p, 0.82, 0.9),
    up2 = part(p, 0.94, 1)
  const x = mix(mix(X(arm.at), X(arm.from), go), X(arm.to), carry)
  const yaw = mix(mix(side(arm.at), side(arm.from), go), side(arm.to), carry) * (Math.PI / 2)
  const tuck = Math.max(Math.sin(go * Math.PI) * (there > 0.1 ? 1 : 0), Math.sin(carry * Math.PI))
  const dip = Math.max(down1 - up1, down2 - up2)
  return {
    x,
    yaw,
    out: mix(reach, tucked, tuck),
    y: mix(high, low, dip),
    holding: p > there + 0.1 && p < 0.92,
    grip: p > there + 0.1 && p < 0.92 ? 0 : 1,
  }
}

const L1 = 1.35,
  L2 = 1.35,
  shoulder = 0.95
function Robot({ live }: { live: React.RefObject<Lab> }) {
  const base = useRef<THREE.Group>(null),
    turn = useRef<THREE.Group>(null),
    upper = useRef<THREE.Group>(null),
    lower = useRef<THREE.Group>(null),
    hand = useRef<THREE.Group>(null)
  const tube = useRef<THREE.Group>(null),
    tubeMat = useRef<THREE.MeshStandardMaterial>(null),
    capMat = useRef<THREE.MeshStandardMaterial>(null),
    left = useRef<THREE.Mesh>(null),
    right = useRef<THREE.Mesh>(null)
  const smooth = useRef({ x: X('in'), yaw: (side('in') * Math.PI) / 2, out: 1.35, y: 1.8, grip: 1 })
  useFrame((_, dt) => {
    const l = live.current,
      want = pose(l.arm, labTime(l)),
      s = smooth.current
    const k = 1 - Math.exp(-dt * (l.speed > 200 ? 60 : 22)) // a little softness hides the steps between messages
    s.x = mix(s.x, want.x, k)
    s.yaw = mix(s.yaw, want.yaw, k)
    s.out = mix(s.out, want.out, k)
    s.y = mix(s.y, want.y, k)
    s.grip = mix(s.grip, want.grip, k)
    base.current!.position.x = s.x
    turn.current!.rotation.y = -s.yaw + Math.PI / 2 // the arm is modelled reaching along +z
    // Two bones and a target: the law of cosines gives both joint angles.
    const h = s.y + 0.42 - shoulder,
      d = Math.min(L1 + L2 - 0.01, Math.hypot(s.out, h))
    const a = Math.atan2(h, s.out),
      b = Math.acos((L1 * L1 + d * d - L2 * L2) / (2 * L1 * d)),
      c = Math.acos((L1 * L1 + L2 * L2 - d * d) / (2 * L1 * L2))
    upper.current!.rotation.x = -(a + b)
    lower.current!.rotation.x = Math.PI - c
    hand.current!.rotation.x = a + b - (Math.PI - c) // keeps the hand pointing straight down
    left.current!.position.x = -0.09 - s.grip * 0.06
    right.current!.position.x = 0.09 + s.grip * 0.06
    const id = l.arm.tube,
      info = id !== undefined && id !== null ? l.names[id] : undefined
    tube.current!.visible = want.holding && !!info
    if (info) {
      tubeMat.current!.color.set(colorOf(info.recipe))
      capMat.current!.color.set(info.urgent ? '#b3261e' : '#f5f8f6')
    }
  })
  const skin = <meshStandardMaterial color="#f7faf8" roughness={0.35} />,
    joint = <meshStandardMaterial color="#1f3a9e" roughness={0.4} />
  return (
    <group ref={base}>
      <RoundedBox args={[0.85, 0.3, 0.8]} radius={0.06} position={[0, 0.33, 0]} castShadow>
        <meshStandardMaterial color="#16231f" />
      </RoundedBox>
      <group ref={turn}>
        <mesh position={[0, 0.66, 0]} castShadow>
          <cylinderGeometry args={[0.24, 0.3, 0.42, 28]} />
          {skin}
        </mesh>
        <group position={[0, shoulder, 0]}>
          <mesh rotation-z={Math.PI / 2} castShadow>
            <cylinderGeometry args={[0.2, 0.2, 0.44, 24]} />
            {joint}
          </mesh>
          <group ref={upper}>
            <mesh position={[0, 0, L1 / 2]} rotation-x={Math.PI / 2} castShadow>
              <capsuleGeometry args={[0.125, L1 - 0.1, 8, 20]} />
              {skin}
            </mesh>
            <group position={[0, 0, L1]}>
              <mesh rotation-z={Math.PI / 2} castShadow>
                <cylinderGeometry args={[0.165, 0.165, 0.36, 24]} />
                {joint}
              </mesh>
              <group ref={lower}>
                <mesh position={[0, 0, L2 / 2]} rotation-x={Math.PI / 2} castShadow>
                  <capsuleGeometry args={[0.095, L2 - 0.1, 8, 20]} />
                  {skin}
                </mesh>
                <group position={[0, 0, L2]}>
                  <mesh rotation-z={Math.PI / 2}>
                    <cylinderGeometry args={[0.12, 0.12, 0.28, 20]} />
                    {joint}
                  </mesh>
                  <group ref={hand}>
                    <mesh position={[0, -0.14, 0]}>
                      <boxGeometry args={[0.3, 0.12, 0.16]} />
                      <meshStandardMaterial color="#16231f" />
                    </mesh>
                    <mesh ref={left} position={[-0.12, -0.29, 0]}>
                      <boxGeometry args={[0.04, 0.22, 0.1]} />
                      <meshStandardMaterial color="#5c6f67" />
                    </mesh>
                    <mesh ref={right} position={[0.12, -0.29, 0]}>
                      <boxGeometry args={[0.04, 0.22, 0.1]} />
                      <meshStandardMaterial color="#5c6f67" />
                    </mesh>
                    <group ref={tube} position={[0, -0.42, 0]}>
                      <mesh castShadow>
                        <cylinderGeometry args={[0.065, 0.065, 0.34, 14]} />
                        <meshStandardMaterial ref={tubeMat} />
                      </mesh>
                      <mesh position={[0, 0.2, 0]}>
                        <cylinderGeometry args={[0.078, 0.078, 0.09, 14]} />
                        <meshStandardMaterial ref={capMat} />
                      </mesh>
                    </group>
                  </group>
                </group>
              </group>
            </group>
          </group>
        </group>
      </group>
    </group>
  )
}
