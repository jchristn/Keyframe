import { useId } from 'react';
import { useLocale } from '../i18n';
import { formatNumber, formatTimestamp } from '../i18n/formatters';
import { clampNumber } from './AnalysisParts';

export const DEFAULT_OCR = { Enable: false, Languages: '', SampleIntervalMs: '1000', MaxFrames: '300', Context: false };
const OCR_LANGUAGE = /^[A-Za-z][A-Za-z0-9_]{1,31}$/;

function splitLanguages(text) {
  return (text || '').split(/[\s,+]+/).filter(Boolean);
}

/** i18n key of the problem with an OCR form, or null. */
export function validateOcr(value) {
  if (!value.Enable) return null;
  const languages = splitLanguages(value.Languages);
  return languages.length > 8 || languages.some((l) => !OCR_LANGUAGE.test(l)) ? 'evidence.ocr.languagesInvalid' : null;
}

/** OcrSpec for a request, or null when OCR is off. */
export function toOcrSpec(value, video = false) {
  if (!value.Enable) return null;
  const spec = { Enable: true };
  const languages = splitLanguages(value.Languages);
  if (languages.length) spec.Languages = languages;
  if (video) {
    spec.SampleIntervalMs = clampNumber(value.SampleIntervalMs, 100, 600000, 1000);
    spec.MaxFrames = clampNumber(value.MaxFrames, 1, 5000, 300);
  }
  if (value.Context) spec.Context = { Enable: true };
  return spec;
}

/** One labeled checkbox with optional help. */
export function ToggleOption({ label, checked, onChange, disabled = false, help = null }) {
  return (
    <>
      <label className="checkbox-row">
        <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} disabled={disabled} />
        <span>{label}</span>
      </label>
      {help ? <p className="help-text">{help}</p> : null}
    </>
  );
}

/** Form panel for Functions.Ocr. */
export function OcrOptions({ value, onChange, video = false, disabled = false, error = null }) {
  const { t } = useLocale();
  const id = useId();
  const set = (patch) => onChange({ ...value, ...patch });
  return (
    <section className="panel">
      <h2 className="panel-title">{t('evidence.ocr.title')}</h2>
      <label className="toggle-row">
        <input type="checkbox" checked={value.Enable} onChange={(e) => set({ Enable: e.target.checked })} disabled={disabled} />
        <span>{t('evidence.ocr.enable')}</span>
      </label>
      <p className="help-text">{t('evidence.ocr.help')}</p>
      {value.Enable ? (
        <>
          <div className="form-row form-row-wrap">
            <div className="form-field">
              <label htmlFor={id + 'lang'} className="field-label">
                {t('evidence.ocr.languages')}
              </label>
              <input id={id + 'lang'} className="mono" value={value.Languages} onChange={(e) => set({ Languages: e.target.value })} disabled={disabled} aria-invalid={!!error || undefined} />
              <p className="help-text">{t('evidence.ocr.languagesHelp')}</p>
              {error ? <div className="field-error">{t(error)}</div> : null}
            </div>
            {video ? (
              <>
                <div className="form-field form-field-sm">
                  <label htmlFor={id + 'interval'} className="field-label">
                    {t('evidence.ocr.interval')}
                  </label>
                  <input id={id + 'interval'} type="number" min={100} max={600000} step={100} value={value.SampleIntervalMs} onChange={(e) => set({ SampleIntervalMs: e.target.value })} disabled={disabled} />
                </div>
                <div className="form-field form-field-sm">
                  <label htmlFor={id + 'frames'} className="field-label">
                    {t('evidence.ocr.maxFrames')}
                  </label>
                  <input id={id + 'frames'} type="number" min={1} max={5000} value={value.MaxFrames} onChange={(e) => set({ MaxFrames: e.target.value })} disabled={disabled} />
                </div>
              </>
            ) : null}
          </div>
          <ToggleOption label={t('evidence.ocr.context')} checked={value.Context} onChange={(Context) => set({ Context })} disabled={disabled} />
        </>
      ) : null}
    </section>
  );
}

/** Transcribe.Subtitles and Transcribe.Diarize toggles. value: { UseSubtitles, Diarize }. */
export function TranscriptSourceOptions({ value, onChange, disabled = false }) {
  const { t } = useLocale();
  return (
    <>
      <ToggleOption label={t('evidence.subtitles.asTranscript')} checked={!!value.UseSubtitles} onChange={(UseSubtitles) => onChange({ ...value, UseSubtitles })} disabled={disabled} />
      <ToggleOption label={t('evidence.speakers.enable')} checked={!!value.Diarize} onChange={(Diarize) => onChange({ ...value, Diarize })} disabled={disabled} help={t('evidence.speakers.help')} />
    </>
  );
}

/** Add the TranscriptSourceOptions choices to a TranscribeSpec. */
export function applyTranscriptSource(spec, value) {
  if (value.UseSubtitles) spec.Subtitles = { Enable: true };
  if (value.Diarize) spec.Diarize = { Enable: true };
}

/** Recognized text of an image (Lines) or a video (Entries). */
export function OcrPanel({ ocr }) {
  const { t, locale } = useLocale();
  const video = !!(ocr && ocr.Entries);
  const rows = (ocr && (ocr.Entries || ocr.Lines)) || [];
  if (!rows.length) return <p className="muted">{t('evidence.ocr.none')}</p>;
  return (
    <div className="table-scroll">
      <table className="data-table">
        <thead>
          <tr>
            <th scope="col">{video ? t('evidence.columns.time') : t('evidence.columns.position')}</th>
            <th scope="col">{t('evidence.columns.text')}</th>
            <th scope="col">{t('evidence.columns.confidence')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row, i) => (
            <tr key={i}>
              <td className="mono cell-nowrap">
                {video ? formatTimestamp(row.StartMs, locale) + ' - ' + formatTimestamp(row.EndMs, locale) : [row.Box.X, row.Box.Y, row.Box.Width, row.Box.Height].join(', ')}
              </td>
              <td dir="auto" style={{ whiteSpace: 'pre-line' }}>
                {row.Text}
              </td>
              <td>{formatNumber(row.Confidence, locale, { maximumFractionDigits: 0 })}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function trackLabel(t, track) {
  return ['#' + track.Index, track.Language, track.Title, track.Codec, track.Default ? t('evidence.subtitles.default') : null, track.Forced ? t('evidence.subtitles.forced') : null].filter(Boolean).join(' · ');
}

/** Every subtitle track with its segments. */
export function SubtitlesPanel({ subtitles }) {
  const { t, locale } = useLocale();
  if (!subtitles || !subtitles.length) return <p className="muted">{t('evidence.subtitles.none')}</p>;
  return (
    <div className="transcript">
      {subtitles.map((item) => (
        <details key={item.Track.Index} open={item.Extracted && !item.Track.Forced}>
          <summary>{trackLabel(t, item.Track)}</summary>
          {item.Extracted ? (
            <ol className="transcript-list">
              {item.Segments.map((s, i) => (
                <li key={i}>
                  <span className="mono transcript-time">
                    {formatTimestamp(s.StartMs, locale)} - {formatTimestamp(s.EndMs, locale)}
                  </span>
                  <span dir="auto">{s.Text}</span>
                </li>
              ))}
            </ol>
          ) : (
            <p className="muted">{item.Reason === 'ImageBased' ? t('evidence.subtitles.imageBased') : t('evidence.subtitles.notExtracted')}</p>
          )}
        </details>
      ))}
    </div>
  );
}

/** Chapters, subtitle tracks, and image metadata from MediaProperties. */
export function ContainerDetails({ properties }) {
  const { t, locale } = useLocale();
  const chapters = properties.Chapters || [];
  const tracks = properties.SubtitleTracks || [];
  const m = properties.Metadata;
  const rows = m
    ? [
        ['captureTime', m.CaptureTime],
        ['location', m.Gps ? m.Gps.Latitude + ', ' + m.Gps.Longitude : null],
        ['camera', [m.CameraMake, m.CameraModel].filter(Boolean).join(' ')],
        ['lens', [m.LensMake, m.LensModel].filter(Boolean).join(' ')],
        ['orientation', m.Orientation],
        ['title', m.Title],
        ['caption', m.Caption],
        ['keywords', (m.Keywords || []).join(', ')],
        ['creator', m.Creator],
        ['copyright', m.Copyright]
      ].filter(([, v]) => v !== null && v !== undefined && v !== '')
    : [];
  return (
    <>
      {rows.length ? (
        <>
          <div className="section-label">{t('evidence.metadata.heading')}</div>
          <dl className="kv-grid">
            {rows.map(([k, v]) => (
              <div key={k}>
                <dt>{t('evidence.metadata.' + k)}</dt>
                <dd dir="auto">{v}</dd>
              </div>
            ))}
          </dl>
        </>
      ) : null}
      {chapters.length ? (
        <>
          <div className="section-label">{t('evidence.chapters')}</div>
          <dl className="kv-grid">
            {chapters.map((c) => (
              <div key={c.Index}>
                <dt className="mono">
                  {formatTimestamp(c.StartMs, locale)} - {formatTimestamp(c.EndMs, locale)}
                </dt>
                <dd dir="auto">{c.Title || '#' + (c.Index + 1)}</dd>
              </div>
            ))}
          </dl>
        </>
      ) : null}
      {tracks.length ? (
        <>
          <div className="section-label">{t('evidence.subtitleTracks')}</div>
          <ul>
            {tracks.map((track) => (
              <li key={track.Index}>{trackLabel(t, track)}</li>
            ))}
          </ul>
        </>
      ) : null}
    </>
  );
}
