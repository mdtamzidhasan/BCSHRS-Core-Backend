import { useQuery } from "@tanstack/react-query";
import { ActivityIndicator, PixelRatio, Platform, StyleSheet, View } from "react-native";
import { WebView } from "react-native-webview";

import { API_BASE_URL } from "@/lib/config";
import { useSession } from "@/store/session";
import { palette, radius, spacing } from "@/theme/tokens";

import { ErrorState } from "./state-views";

/**
 * The API answers every report twice: as a PDF (`.../payslip.pdf?...`) and as HTML on the same route without ".pdf"
 * (`.../payslip?...`, `.../print?...`). The HTML has real text, headings, table captions and row/column headers, so a
 * screen reader (VoiceOver, TalkBack) can read it, where the PDF preview is only a picture.
 */
export function htmlPathOf(pdfPath: string): string {
  return pdfPath.replace(/\.pdf(?=\?|$)/, "");
}

/** Fetched with the session's Bearer token, like the PDF download (not through the dotnet.ts adapter). */
async function fetchReportHtml(path: string): Promise<string> {
  const { accessToken } = useSession.getState();
  const response = await fetch(`${API_BASE_URL}${path}`, {
    headers: {
      Accept: "text/html, application/json",
      ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}),
    },
  });
  const body = await response.text();

  if (!response.ok) {
    let message = "The report is not available.";

    try {
      const json = JSON.parse(body) as { message?: string; title?: string };
      message = json.message ?? json.title ?? message;
    } catch {
      /* not JSON: keep the general message */
    }

    throw new Error(message);
  }

  return body;
}

/**
 * The page around the API's HTML fragment. iOS: the text follows the phone's text size (Dynamic Type, -apple-system-body);
 * Android: the WebView's textZoom follows the system font scale. Pinch zoom stays on. Colours: text 16:1, borders 3.5:1.
 */
const CSS = `
html{-webkit-text-size-adjust:100%;${Platform.OS === "ios" ? "font:-apple-system-body;" : ""}}
body{margin:0;padding:12px;background:#fff;color:#1B1F2A;font-family:-apple-system,Roboto,"Segoe UI",sans-serif;line-height:150%}
.sr-only{position:absolute;inline-size:1px;block-size:1px;padding:0;margin:-1px;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0}
h3{font-size:1.15em;margin:.75em 0}
table{border-collapse:collapse;width:100%;margin:0 0 1em}
th,td{border:1px solid #80889A;padding:4px 6px;vertical-align:top;overflow-wrap:anywhere}
th{text-align:left}
img{max-width:100%;height:auto}
.report-message{font-weight:bold}
`;

function documentOf(fragment: string): string {
  return `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><style>${CSS}</style></head><body><main>${fragment}</main></body></html>`;
}

interface Props {
  /** The PDF path the viewer uses (`serverPdfPath`); the HTML is the same route without ".pdf". */
  pdfPath: string;
}

/** The report as readable text (HTML from the API). No JavaScript, and links do not navigate away. */
export function ReportHtml({ pdfPath }: Props) {
  const path = htmlPathOf(pdfPath);
  const report = useQuery({
    queryKey: ["report-html", path],
    queryFn: () => fetchReportHtml(path),
    gcTime: 0,
    staleTime: 0,
    retry: false,
  });

  if (report.isPending) {
    return (
      <View style={styles.center} accessible accessibilityRole="progressbar" accessibilityLabel="Loading the report text" accessibilityLiveRegion="polite">
        <ActivityIndicator color={palette.primary} />
      </View>
    );
  }

  if (report.isError) {
    return <ErrorState error={report.error} onRetry={() => void report.refetch()} />;
  }

  // The frame is NOT `accessible`: that would turn the whole page into one element. Left as it is, VoiceOver and TalkBack
  // move through the headings, paragraphs and table cells inside the WebView.
  return (
    <View style={styles.frame}>
      <WebView
        source={{ html: documentOf(report.data) }}
        originWhitelist={["*"]}
        javaScriptEnabled={false}
        onShouldStartLoadWithRequest={(request) => request.url.startsWith("about:") || request.url.startsWith("data:")}
        textZoom={Math.round(PixelRatio.getFontScale() * 100)}
        nestedScrollEnabled
        style={styles.web}
      />
    </View>
  );
}

const styles = StyleSheet.create({
  center: { height: 220, alignItems: "center", justifyContent: "center" },
  frame: {
    height: 560,
    borderRadius: radius.md,
    overflow: "hidden",
    borderWidth: 1,
    borderColor: palette.border,
    backgroundColor: palette.white,
    marginBottom: spacing.md,
  },
  web: { flex: 1, backgroundColor: palette.white },
});
