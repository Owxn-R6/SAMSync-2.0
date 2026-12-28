import React, { useRef, useState } from 'react';
import { adminApi, ApiError } from '../../api/adminApi';
import { DocumentAssetItem } from '../../types';
import { assetFileError } from './studioModel';
import { confirmDialog } from '../../utils/confirmDialog';

type Toast = (msg: string, kind?: 'info' | 'error') => void;

/** Raster asset uploader: client-side file checks, upload and archive. */
export function useAssetUpload(
  setAssets: React.Dispatch<React.SetStateAction<DocumentAssetItem[]>>,
  onToast: Toast
) {
  const [assetFile, setAssetFile] = useState<File | null>(null);
  const [assetName, setAssetName] = useState('');
  const [assetKey, setAssetKey] = useState('');
  const [assetError, setAssetError] = useState<string | null>(null);
  const [uploadingAsset, setUploadingAsset] = useState(false);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const handleAssetFileSelected = (file: File | null) => {
    setAssetError(null);
    if (!file) {
      setAssetFile(null);
      return;
    }
    const error = assetFileError(file);
    if (error) {
      setAssetFile(null);
      setAssetError(error);
      return;
    }
    setAssetFile(file);
    if (!assetName) {
      setAssetName(file.name.replace(/\.[^.]+$/, ''));
    }
  };

  const handleUploadAsset = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!assetFile) {
      setAssetError('Select a valid PNG, JPEG, or WEBP image (max 2 MB).');
      return;
    }

    setUploadingAsset(true);
    setAssetError(null);
    try {
      const fd = new FormData();
      fd.append('file', assetFile);
      if (assetName.trim()) fd.append('name', assetName.trim());
      if (assetKey.trim()) fd.append('assetKey', assetKey.trim());

      const uploaded = await adminApi.postFormData<DocumentAssetItem>('/api/document-studio/assets', fd);
      setAssets((prev) => [...prev, uploaded]);
      setAssetFile(null);
      setAssetName('');
      setAssetKey('');
      if (fileInputRef.current) fileInputRef.current.value = '';
      onToast(`Uploaded raster asset "${uploaded.name}"`);
    } catch (err) {
      const msg = err instanceof ApiError ? err.message : 'Asset upload failed.';
      setAssetError(msg);
      onToast(msg, 'error');
    } finally {
      setUploadingAsset(false);
    }
  };

  const handleDeleteAsset = async (asset: DocumentAssetItem) => {
    if (!(await confirmDialog({ title: `Archive asset "${asset.name}" (${asset.assetKey})?`, confirmLabel: 'Archive' }))) return;
    try {
      await adminApi.del(`/api/document-studio/assets/${asset.id}`);
      setAssets((prev) => prev.filter((a) => a.id !== asset.id));
      onToast(`Archived asset "${asset.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete asset failed.', 'error');
    }
  };

  return {
    assetFile,
    assetName,
    setAssetName,
    assetKey,
    setAssetKey,
    assetError,
    uploadingAsset,
    fileInputRef,
    handleAssetFileSelected,
    handleUploadAsset,
    handleDeleteAsset,
  };
}

export type AssetUpload = ReturnType<typeof useAssetUpload>;
