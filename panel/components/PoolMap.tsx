// Havuz planı: düz SVG, yerel metre (50 × 25 m). Yön 0° = +y (kuzey), saat yönünde.
export const POOL_W = 50;
export const POOL_H = 25;

export type MapVehicle = { id: string; x: number; y: number; heading: number; online: boolean };

export default function PoolMap({ vehicles, className }: { vehicles: MapVehicle[]; className?: string }) {
  const scale = 12; // px / m
  return (
    <svg
      viewBox={`0 0 ${POOL_W * scale} ${POOL_H * scale}`}
      className={className}
      role="img"
      aria-label="Havuz planı"
    >
      <rect width={POOL_W * scale} height={POOL_H * scale} className="fill-sky-50 stroke-sky-300" strokeWidth={2} />
      {Array.from({ length: POOL_W / 5 - 1 }, (_, i) => (
        <line
          key={i}
          x1={(i + 1) * 5 * scale}
          x2={(i + 1) * 5 * scale}
          y1={0}
          y2={POOL_H * scale}
          className="stroke-sky-100"
        />
      ))}
      {vehicles.map((v) => {
        const cx = v.x * scale;
        const cy = (POOL_H - v.y) * scale; // SVG'de y aşağı doğru
        return (
          <g key={v.id} transform={`translate(${cx} ${cy}) rotate(${v.heading})`}>
            <path d="M0,-10 L7,8 L0,4 L-7,8 Z" className={v.online ? "fill-sky-700" : "fill-slate-400"} />
            <text y={22} textAnchor="middle" className="fill-slate-700 text-[11px]" transform={`rotate(${-v.heading})`}>
              {v.id}
            </text>
          </g>
        );
      })}
    </svg>
  );
}
