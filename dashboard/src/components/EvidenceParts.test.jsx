import { describe, expect, it, vi } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { makeAuth, renderWithProviders } from '../test/render';
import { ContainerDetails, OcrPanel, SubtitlesPanel, toOcrSpec, validateOcr, DEFAULT_OCR } from './EvidenceParts';
import { TranscriptViewer } from './SceneTimeline';
import AnalyzeVideoView from '../views/AnalyzeVideoView';

describe('EvidenceParts', () => {
  it('builds and validates OCR options', () => {
    expect(toOcrSpec(DEFAULT_OCR)).toBeNull();
    expect(toOcrSpec({ ...DEFAULT_OCR, Enable: true, Languages: 'eng, deu', Context: true })).toEqual({ Enable: true, Languages: ['eng', 'deu'], Context: { Enable: true } });
    expect(toOcrSpec({ ...DEFAULT_OCR, Enable: true, MaxFrames: '9999' }, true)).toEqual({ Enable: true, SampleIntervalMs: 1000, MaxFrames: 5000 });
    expect(validateOcr({ ...DEFAULT_OCR, Enable: true, Languages: '../x' })).toBe('evidence.ocr.languagesInvalid');
    expect(validateOcr({ ...DEFAULT_OCR, Enable: true, Languages: 'chi_sim' })).toBeNull();
  });

  it('shows recognized text, subtitles, and metadata', () => {
    renderWithProviders(
      <>
        <OcrPanel ocr={{ Entries: [{ StartMs: 0, EndMs: 2000, Text: 'OPEN', Confidence: 91.2, Lines: [] }] }} />
        <OcrPanel ocr={{ Lines: [] }} />
        <SubtitlesPanel
          subtitles={[
            { Track: { Index: 0, Language: 'eng', Codec: 'subrip', Default: true, TextBased: true }, Extracted: true, Reason: null, Segments: [{ StartMs: 0, EndMs: 900, Text: 'Good morning.' }] },
            { Track: { Index: 1, Codec: 'hdmv_pgs_subtitle', TextBased: false }, Extracted: false, Reason: 'ImageBased', Segments: [] }
          ]}
        />
        <ContainerDetails properties={{ Chapters: [{ Index: 0, Title: 'Opening', StartMs: 0, EndMs: 5000 }], Metadata: { CameraMake: 'Contoso', Gps: { Latitude: 1.5, Longitude: 2.5 }, Keywords: ['night'] } }} />
        <TranscriptViewer transcript={{ Source: 'SpeechToText', SpeakerScope: 'Chunk', Segments: [{ StartMs: 0, EndMs: 1, Text: 'Hello', Speaker: 'CHUNK_01/SPEAKER_00' }] }} />
      </>,
      { auth: makeAuth({ apiClient: {} }) }
    );
    for (const text of ['OPEN', 'No text was recognized.', 'Good morning.', 'Image-based track: listed, not extracted.', 'Opening', 'Contoso', '1.5, 2.5', 'night', 'Source: speech-to-text', 'CHUNK_01/SPEAKER_00:'])
      expect(screen.getByText(text)).toBeInTheDocument();
    expect(screen.getByText(/comparable only within a part/)).toBeInTheDocument();
  });

  it('sends the new video options only when chosen', async () => {
    const user = userEvent.setup();
    const api = { listEndpoints: vi.fn().mockResolvedValue([]), getSettings: vi.fn().mockResolvedValue({}), analyzeVideo: vi.fn().mockRejectedValue(new Error('stop')) };
    renderWithProviders(<AnalyzeVideoView />, { auth: makeAuth({ apiClient: api }) });
    await user.type(screen.getByLabelText('Video URL'), 'https://media.example.com/talk.mp4');
    await user.click(screen.getByRole('button', { name: 'Submit job' }));
    await waitFor(() => expect(api.analyzeVideo).toHaveBeenCalledTimes(1));
    const plain = api.analyzeVideo.mock.calls[0][0];
    expect(plain.FrameSelection).toBeUndefined();
    expect(plain.Functions.Ocr).toBeUndefined();
    expect(plain.Functions.Subtitles).toBeUndefined();
    expect(plain.Functions.Transcribe).toEqual({ Enable: true });

    for (const name of ['Recognize text (OCR)', 'Extract embedded subtitles', 'Label speakers', 'Choose sharp, distinct frames', /Use a subtitle track/]) await user.click(screen.getByRole('checkbox', { name }));
    await user.click(screen.getByRole('button', { name: 'Submit job' }));
    await waitFor(() => expect(api.analyzeVideo).toHaveBeenCalledTimes(2));
    const body = api.analyzeVideo.mock.calls[1][0];
    expect(body.FrameSelection).toEqual({ Mode: 'Quality' });
    expect(body.Functions.Ocr).toEqual({ Enable: true, SampleIntervalMs: 1000, MaxFrames: 300 });
    expect(body.Functions.Subtitles).toEqual({ Enable: true });
    expect(body.Functions.Transcribe).toEqual({ Enable: true, Subtitles: { Enable: true }, Diarize: { Enable: true } });
  });
});
