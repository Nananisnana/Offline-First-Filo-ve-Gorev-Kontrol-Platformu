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

/** Marka işareti: haritadaki araç simgesiyle aynı ok, degrade zeminde. */
export function BrandMark({ size = 32 }: { size?: number }) {
  return (
    <span
      className="inline-flex shrink-0 items-center justify-center rounded-lg bg-linear-to-br from-sky-400 to-indigo-600 shadow-lg shadow-sky-500/20 ring-1 ring-white/10"
      style={{ width: size, height: size }}
      aria-hidden
    >
      <svg viewBox="-12 -12 24 24" width={size * 0.6} height={size * 0.6}>
        <path d="M0,-10 L7,8 L0,4 L-7,8 Z" fill="white" />
      </svg>
    </span>
  );
}

export default function NavBar() {
  const pathname = usePathname();
  const router = useRouter();
  const session = useSession();
  const unacknowledged = useUnacknowledgedCount(!!session && pathname !== "/login");
  const cloud = useIsCloud();

  if (pathname === "/login") return null;

  return (
    <header className="sticky top-0 z-30 border-b border-slate-800/80 bg-slate-950/80 backdrop-blur-md">
      <div className="mx-auto flex h-16 max-w-7xl items-center gap-8 px-6">
        <Link href="/fleet" className="flex items-center gap-3">
          <BrandMark />
          <span className="leading-tight">
            <span className="block text-sm font-semibold text-white">Filo Kontrol</span>
            <span className="block text-[10px] font-medium tracking-[0.14em] text-slate-500 uppercase">
              {cloud ? "Bulut örneği" : "Saha istasyonu"}
            </span>
          </span>
          {cloud && (
            <span className="rounded-md bg-sky-500/15 px-1.5 py-0.5 text-[10px] font-semibold tracking-wider text-sky-300 ring-1 ring-sky-500/30 ring-inset">
              BULUT
            </span>
          )}
        </Link>

        <nav className="flex items-center gap-1">
          {links
            .filter((l) => !l.roles || (session && l.roles.includes(session.role)))
            .map((l) => {
              // Araç ayrıntısı Filo'nun alt sayfasıdır
              const active =
                pathname.startsWith(l.href) || (l.href === "/fleet" && pathname.startsWith("/vehicles"));
              return (
                <Link
                  key={l.href}
                  href={l.href}
                  aria-current={active ? "page" : undefined}
                  className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 text-sm font-medium transition-colors ${
                    active
                      ? "bg-slate-800 text-white shadow-inner shadow-black/20"
                      : "text-slate-400 hover:bg-slate-800/60 hover:text-slate-100"
                  }`}
                >
                  {l.label}
                  {l.href === "/alarms" && unacknowledged > 0 && (
                    <span
                      className="min-w-5 rounded-full bg-rose-500 px-1.5 text-center text-[11px] leading-5 font-semibold text-white"
                      title="Onay bekleyen alarm"
                    >
                      {unacknowledged}
                    </span>
                  )}
                </Link>
              );
            })}
        </nav>

        <div className="ml-auto flex items-center gap-3 text-sm">
          {session && <SyncBadge />}
          <LiveIndicator />
          {session && (
            <>
              <span className="h-6 w-px bg-slate-800" aria-hidden />
              <span className="flex items-center gap-2.5">
                <span className="inline-flex h-8 w-8 items-center justify-center rounded-full bg-slate-800 text-xs font-semibold text-slate-200 uppercase ring-1 ring-slate-700">
                  {session.email.charAt(0)}
                </span>
                <span className="hidden leading-tight lg:block">
                  <span className="block text-xs font-medium text-slate-200">{session.email}</span>
                  <span className="block text-[11px] text-slate-500">{ROLE_LABELS[session.role]}</span>
                </span>
              </span>
            </>
          )}
          <button
            className="rounded-md border border-slate-700 px-2.5 py-1.5 text-xs font-medium text-slate-300 hover:border-slate-600 hover:bg-slate-800 hover:text-white"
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
        <div className="border-t border-sky-500/20 bg-sky-500/10 px-6 py-1.5 text-center text-xs text-sky-300">
          Bulut görünümü (salt okunur): veriler saha örneğinden senkronla gelir; görev, kural, komut ve alarm onayı
          sahadaki panelden yapılır.
        </div>
      )}
    </header>
  );
}
