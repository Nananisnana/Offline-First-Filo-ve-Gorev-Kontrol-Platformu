import { STATE_LABELS, STATE_STYLES } from "@/lib/missions";
import type { MissionState } from "@/lib/types";

export default function MissionStateBadge({ state }: { state: MissionState }) {
  return (
    <span className={`inline-flex rounded-full px-2 py-0.5 text-xs font-medium ${STATE_STYLES[state]}`}>
      {STATE_LABELS[state]}
    </span>
  );
}
