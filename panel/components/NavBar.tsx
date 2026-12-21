"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { apiGet } from "@/lib/api";
import { stopFleetHub } from "@/lib/fleetHub";
import { clearSession, ROLE_LABELS, type Role, useSession } from "@/lib/session";
import type { Alarm } from "@/lib/types";
import { useIsCloud } from "@/lib/system";
import LiveIndicator from "./LiveIndicator";
import SyncBadge from "./SyncBadge";

const links: { href: string; label: string; roles?: Role[] }[] = [
  { href: "/fleet", label: "Filo" },
  { href: "/missions", label: "Görevler" },
  { href: "/alarms", label: "Alarmlar" },
  { href: "/rules", label: "Kurallar" },
  { href: "/audit", label: "Denetim", roles: ["admin"] },
];

/** Onay bekleyen alarm sayısı; hub'ın `AlarmRaised/Acknowledged` olayları `["alarms"]` anahtarını tazeler. */
function useUnacknowledgedCount(enabled: boolean): number {
  const { data } = useQuery({
    queryKey: ["alarms", "badge"],
    queryFn: () => apiGet<Alarm[]>("/api/alarms?state=raised&limit=500"),
    enabled,
    refetchInterval: 30_000,
  });
  return data?.length ?? 0;
}

export default function NavBar() {
  const pathname = usePathname();
  const router = useRouter();
  const session = useSession();
  const unacknowledged = useUnacknowledgedCount(!!session && pathname !== "/login");
  const cloud = useIsCloud();

  if (pathname === "/login") return null;

  return (
    <nav className="border-b border-slate-200 bg-white">
      <div className="mx-auto flex max-w-6xl items-center gap-6 px-6 py-3">
        <span className="font-semibold">
          Filo Kontrol
          {cloud && (
            <span className="ml-2 rounded bg-sky-600 px-1.5 py-0.5 text-xs font-semibold text-white">BULUT</span>
          )}
        </span>
        {links
          .filter((l) => !l.roles || (session && l.roles.includes(session.role)))
          .map((l) => (
            <Link
              key={l.href}
              href={l.href}
              className={
                pathname.startsWith(l.href) ? "font-medium text-sky-700" : "text-slate-600 hover:text-slate-900"
              }
            >
              {l.label}
              {l.href === "/alarms" && unacknowledged > 0 && (
                <span
                  className="ml-1 rounded-full bg-rose-600 px-1.5 py-0.5 text-xs font-semibold text-white"
                  title="Onay bekleyen alarm"
                >
                  {unacknowledged}
                </span>
              )}
            </Link>
          ))}
        <div className="ml-auto flex items-center gap-3 text-sm text-slate-600">
          {session && <SyncBadge />}
          <LiveIndicator />
          {session && (
            <span>
              {session.email}{" "}
              <span className="rounded bg-slate-100 px-1.5 py-0.5 text-xs text-slate-700">
                {ROLE_LABELS[session.role]}
              </span>
            </span>
          )}
          <button
            className="rounded border border-slate-300 px-2 py-1 hover:bg-slate-100"
            onClick={() => {
              void stopFleetHub();
              clearSession();
              router.push("/login");
            }}
          >
            Çıkış
          </button>
        </div>
      </div>
      {cloud && (
        <div className="border-t border-sky-100 bg-sky-50 px-6 py-1.5 text-center text-xs text-sky-800">
          Bulut görünümü (salt okunur): veriler saha örneğinden senkronla gelir; görev, kural, komut ve alarm onayı
          sahadaki panelden yapılır.
        </div>
      )}
    </nav>
  );
}
