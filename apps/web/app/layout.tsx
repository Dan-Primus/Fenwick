import type { Metadata } from "next";
import { Fraunces, Spectral } from "next/font/google";
import "./globals.css";
import { SiteNav } from "./site-nav";

// Display face (warm serif) for names and headings.
const fraunces = Fraunces({
  variable: "--font-fraunces",
  subsets: ["latin"],
  display: "swap",
});

// Body face. Non-variable, so weights/styles are enumerated.
const spectral = Spectral({
  variable: "--font-spectral",
  subsets: ["latin"],
  weight: ["400", "500", "600"],
  style: ["normal", "italic"],
  display: "swap",
});

export const metadata: Metadata = {
  title: "Fenwick · Palefox Labs",
  description: "A safety-first interactive NPC world — orchestrators, not oracles.",
};

export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>) {
  return (
    <html
      lang="en"
      className={`${fraunces.variable} ${spectral.variable} h-full antialiased`}
    >
      <body className="min-h-full flex flex-col">
        <SiteNav />
        {children}
      </body>
    </html>
  );
}
