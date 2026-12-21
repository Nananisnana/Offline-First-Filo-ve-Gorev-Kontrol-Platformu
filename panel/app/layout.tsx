import type { Metadata } from "next";
import "./globals.css";

export const metadata: Metadata = {
  title: "Filo Kontrol",
  description: "Offline-first filo ve görev kontrol paneli",
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return (
    <html lang="tr">
      <body className="min-h-screen">{children}</body>
    </html>
  );
}
