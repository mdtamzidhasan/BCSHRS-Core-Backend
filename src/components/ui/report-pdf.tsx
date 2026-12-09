import { useQuery } from "@tanstack/react-query";
import { useEffect, useState } from "react";
import { AccessibilityInfo, ActivityIndicator, StyleSheet, View } from "react-native";
import { WebView } from "react-native-webview";

import { serverPdfPath } from "@/api/pdf-routes";
import { downloadToCache, shareFile } from "@/lib/files";
import { palette, radius, spacing } from "@/theme/tokens";

import { Button } from "./button";
import { ReportHtml } from "./report-html";
import { SegmentedToggle } from "./segmented-toggle";
import { ErrorState } from "./state-views";
import { toast } from "./toast";

type ViewMode = "text" | "pdf";

const VIEW_OPTIONS: { value: ViewMode; label: string }[] = [
  { value: "text", label: "Text view" },
  { value: "pdf", label: "PDF view" },
];

interface Props {
  /** The report endpoint, e.g. `/member/reports/payslip`. */
  path: string;
  /** The report's filters (income_year, month, employee_code, type, value ...). */
  params: object;
  /** Base of the saved file name, e.g. `payslip`. */
  fileName: string;
  /** Every employee of the scope (`type` / `value`) in one file (admin home). */
  print?: boolean;
}

/** pdf.js draws the PDF in the WebView (the API does not host it). */
const PDFJS = "https://cdnjs.cloudflare.com/ajax/libs/pdf.js/3.11.174";

/**
 * The page WebView shows: pdf.js draws the PDF bytes it is given, page by page. The app makes no PDF itself — these are the
 * bytes the API returned, the same file the website shows.
 */
function viewerHtml(base64: string): string {
  return `<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=5, user-scalable=yes">
<style>html,body{margin:0;background:#8a8a8a}#pages{display:flex;flex-direction:column;align-items:center;gap:8px;padding:8px 0}canvas{width:100%;height:auto;background:#fff;box-shadow:0 1px 4px rgba(0,0,0,.4)}</style>
<script src="${PDFJS}/pdf.min.js"></script></head><body><div id="pages"></div><script>
pdfjsLib.GlobalWorkerOptions.workerSrc='${PDFJS}/pdf.worker.min.js';
var raw=atob('${base64}'),bytes=new Uint8Array(raw.length);for(var i=0;i<raw.length;i++)bytes[i]=raw.charCodeAt(i);
pdfjsLib.getDocument({data:bytes}).promise.then(async function(pdf){
 for(var n=1;n<=pdf.numPages;n++){var page=await pdf.getPage(n),vp=page.getViewport({scale:2}),c=document.createElement('canvas');c.width=vp.width;c.height=vp.height;document.getElementById('pages').appendChild(c);await page.render({canvasContext:c.getContext('2d'),viewport:vp}).promise;}
}).catch(function(e){document.body.innerHTML='<p role="alert" style="color:#1B1F2A;background:#fff;margin:16px;padding:16px;border-radius:8px">The PDF could not be shown: '+e.message+'</p>';});
</script></body></html>`;
}

/** "%PDF" in base64. An error of the API (403, 404, 409 with `{ message }`) is saved by the download as a small JSON file instead. */
const PDF_MAGIC = "JVBERi";

function messageOfSavedError(base64: string): string {
  try {
    const body = JSON.parse(atob(base64)) as { message?: string; title?: string };

    return body.message ?? body.title ?? "The report is not available.";
  } catch {
    return "The report is not available.";
  }
}

/**
 * The report as the PDF the API makes (the same bytes "Save as PDF" shares): downloaded once into the app cache, shown page by
 * page, and the button below shares that very file.
 */
export function ReportPdf({ path, params, fileName, print = false }: Props) {
  const filters = params as Record<string, string | undefined>;
  const url = serverPdfPath(path, filters, print);
  const stamp = [
    filters.income_year,
    filters.pf_year,
    filters.month,
    print ? "all" : filters.employee_code,
  ]
    .filter(Boolean)
    .join("-");
  const name = `${fileName}${stamp ? `-${stamp}` : ""}.pdf`;

  // PDF first, as before; with VoiceOver / TalkBack on, the readable text first (the PDF preview is a picture to them).
  const [mode, setMode] = useState<ViewMode>("pdf");

  useEffect(() => {
    let live = true;

    void AccessibilityInfo.isScreenReaderEnabled().then((on) => {
      if (live && on) setMode("text");
    });

    return () => {
      live = false;
    };
  }, []);

  const pdf = useQuery({
    queryKey: ["report-pdf", url],
    queryFn: async () => {
      const file = await downloadToCache(url, name);
      const base64 = await file.base64();

      if (!base64.startsWith(PDF_MAGIC)) {
        throw new Error(messageOfSavedError(base64));
      }

      return { file, base64 };
    },
    gcTime: 0,
    staleTime: 0,
    retry: false,
  });

  const save = async () => {
    if (!pdf.data) return;

    try {
      await shareFile(pdf.data.file, "application/pdf");
    } catch (error) {
      toast.error(
        error instanceof Error ? error.message : "The PDF could not be saved.",
      );
    }
  };

  const toggle = (
    <View style={styles.toggle}>
      <SegmentedToggle options={VIEW_OPTIONS} value={mode} onChange={setMode} />
    </View>
  );

  const saveButton = pdf.isSuccess ? (
    <Button
      title="Save as PDF"
      icon="document-text-outline"
      variant="info"
      onPress={() => void save()}
    />
  ) : null;

  if (mode === "text") {
    return (
      <>
        {toggle}
        <ReportHtml pdfPath={url} />
        {saveButton}
      </>
    );
  }

  if (pdf.isPending) {
    return (
      <>
        {toggle}
        <View style={styles.center} accessible accessibilityRole="progressbar" accessibilityLabel="Loading the report" accessibilityLiveRegion="polite">
          <ActivityIndicator color={palette.primary} />
        </View>
      </>
    );
  }

  if (pdf.isError) {
    return (
      <>
        {toggle}
        <ErrorState error={pdf.error} onRetry={() => void pdf.refetch()} />
      </>
    );
  }

  return (
    <>
      {toggle}
      {/* The pages are drawn on a canvas (a picture): a screen reader cannot read them. It is told so and pointed to the readable ways. */}
      <View style={styles.frame} accessible accessibilityRole="image" accessibilityLabel="Preview of the report as a PDF page picture." accessibilityHint="Not readable by a screen reader. Choose Text view above to hear the report, or use Save as PDF to open the file in your PDF reader.">
        <WebView
          source={{ html: viewerHtml(pdf.data.base64), baseUrl: "https://localhost" }}
          originWhitelist={["*"]}
          javaScriptEnabled
          scalesPageToFit
          nestedScrollEnabled
          style={styles.web}
        />
      </View>
      {saveButton}
    </>
  );
}

const styles = StyleSheet.create({
  center: { height: 220, alignItems: "center", justifyContent: "center" },
  toggle: { marginBottom: spacing.md },
  frame: {
    height: 560,
    borderRadius: radius.md,
    overflow: "hidden",
    borderWidth: 1,
    borderColor: palette.border,
    backgroundColor: "#8a8a8a",
    marginBottom: spacing.md,
  },
  web: { flex: 1, backgroundColor: "#8a8a8a" },
});
