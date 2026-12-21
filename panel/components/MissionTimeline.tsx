import { describeEvent } from "@/lib/missions";
import type { MissionEvent } from "@/lib/types";

type Props = {
  events: MissionEvent[];
  /** Tekrar oynatmada: o ana kadar oluşmuş olaylar vurgulanır, sonrakiler soluk. */
  upTo?: number;
};

/** Görev akışının olayları (olay kaynağı). `applied = false` olaylar kayıtta durur ama durumu değiştirmemiştir. */
export default function MissionTimeline({ events, upTo }: Props) {
  return (
    <section className="card p-4 text-sm">
      <h2 className="mb-2 font-semibold">Olay kaydı ({events.length})</h2>
      <ol className="space-y-1">
        {events.map((e) => {
          const future = upTo !== undefined && Date.parse(e.occurredAt) > upTo;
          return (
            <li
              key={e.globalSeq}
              className={`flex flex-wrap items-baseline gap-2 ${future ? "opacity-30" : ""} ${e.applied ? "" : "text-slate-500 line-through"}`}
              title={e.applied ? undefined : "Durum makinesine uymadı: kayıtta ama durumu değiştirmedi"}
            >
              <span className="w-8 text-right font-mono text-xs text-slate-500">v{e.version}</span>
              <span className="font-mono text-xs text-slate-400">
                {new Date(e.occurredAt).toLocaleTimeString("tr-TR")}
              </span>
              <span
                className={`rounded px-1.5 text-[10px] uppercase ${e.source === "agent" ? "bg-sky-500/15 text-sky-300" : "bg-slate-800 text-slate-200"}`}
              >
                {e.source === "agent" ? "araç" : "sunucu"}
              </span>
              <span>{describeEvent(e)}</span>
              {!e.applied && <span className="text-xs no-underline">(uygulanmadı)</span>}
            </li>
          );
        })}
      </ol>
    </section>
  );
}
