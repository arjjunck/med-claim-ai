import type { Metadata } from "next";
import "../src/index.css";
import Monitoring from "../src/components/Monitoring";

export const metadata: Metadata = {
  title: "MediClaim AI",
  description: "Medical policy assistant and claim compliance review",
};

export default function RootLayout({ children }: { children: React.ReactNode }) {
  return (
    <html lang="en">
      <body>
        <Monitoring />
        {children}
      </body>
    </html>
  );
}
