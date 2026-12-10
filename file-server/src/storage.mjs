/**
 * @file storage.mjs
 * 檔案本體儲存：本機檔案系統（開發）或 S3／MinIO（正式）。資料庫只存 metadata，不存檔案本體。
 *
 * 兩種 driver 介面相同：
 * - put(key, tempPath, contentType) → boolean：僅在物件尚不存在時寫入並回傳 true；已存在時不覆寫並回傳 false
 * - remove(key)
 * - open(key) → { size, stream(range?) } 或 null（不存在）
 */
import { constants as fsConstants, createReadStream } from 'node:fs';
import { copyFile, link, mkdir, rm, stat } from 'node:fs/promises';
import { dirname, resolve, sep } from 'node:path';
import { PassThrough } from 'node:stream';
import { CreateBucketCommand, DeleteObjectCommand, GetObjectCommand, HeadBucketCommand, HeadObjectCommand, PutObjectCommand, S3Client } from '@aws-sdk/client-s3';

/**
 * @param {{ driver: string, root: string, bucket: string, s3: { endpoint?: string, region: string, accessKey: string, secretKey: string } }} options
 * @returns {{ driver: string, put: (key: string, tempPath: string, contentType?: string) => Promise<boolean>, remove: (key: string) => Promise<void>, open: (key: string) => Promise<{ size: number, stream: (range?: { start: number, end: number }) => import('node:stream').Readable } | null> }}
 */
export function createStorage(options) {
  return options.driver === 's3' ? createS3Storage(options) : createFileSystemStorage(options.root);
}

function createFileSystemStorage(root) {
  const objectsRoot = resolve(root, 'objects');

  /** storage key 由 API 產生（{companyId}/{yyyy}/{MM}/{fileId}），仍再檢查一次不能跳出根目錄。 */
  function localPath(key) {
    const path = resolve(objectsRoot, key);
    if (!path.startsWith(objectsRoot + sep)) throw new Error('儲存路徑不合法。');
    return path;
  }

  return {
    driver: 'filesystem',
    async put(key, tempPath) {
      const target = localPath(key);
      await mkdir(dirname(target), { recursive: true });
      // rename 在 POSIX 會靜默覆蓋既有檔案；改用 link（跨掛載點退回 COPYFILE_EXCL）確保目標已存在時原子性失敗，避免重送 token 覆蓋正式檔。
      try {
        await link(tempPath, target);
      } catch (error) {
        if (error?.code === 'EEXIST') {
          await rm(tempPath, { force: true });
          return false;
        }
        if (error?.code !== 'EXDEV') throw error;
        try {
          await copyFile(tempPath, target, fsConstants.COPYFILE_EXCL);
        } catch (copyError) {
          if (copyError?.code === 'EEXIST') {
            await rm(tempPath, { force: true });
            return false;
          }
          throw copyError;
        }
      }
      await rm(tempPath, { force: true });
      return true;
    },
    async remove(key) {
      await rm(localPath(key), { force: true });
    },
    async open(key) {
      const path = localPath(key);
      try {
        const { size } = await stat(path);
        return { size, stream: (range) => createReadStream(path, range) };
      } catch (error) {
        if (error?.code === 'ENOENT') return null;
        throw error;
      }
    },
  };
}

function createS3Storage(options) {
  const client = new S3Client({
    endpoint: options.s3.endpoint,
    region: options.s3.region,
    forcePathStyle: true,
    credentials: { accessKeyId: options.s3.accessKey, secretAccessKey: options.s3.secretKey },
  });
  let bucketReady = false;

  async function ensureBucket() {
    if (bucketReady) return;
    try {
      await client.send(new HeadBucketCommand({ Bucket: options.bucket }));
    } catch {
      await client.send(new CreateBucketCommand({ Bucket: options.bucket }));
    }
    bucketReady = true;
  }

  return {
    driver: 's3',
    async put(key, tempPath, contentType) {
      await ensureBucket();
      try {
        await client.send(new HeadObjectCommand({ Bucket: options.bucket, Key: key }));
        await rm(tempPath, { force: true });
        return false;
      } catch (error) {
        if (error?.name !== 'NotFound' && error?.$metadata?.httpStatusCode !== 404) throw error;
      }
      const { size } = await stat(tempPath);
      const body = createReadStream(tempPath);
      try {
        // If-None-Match: * 在 MinIO／S3 端原子性拒絕覆寫，防範併發重送在 HeadObject 與 PutObject 之間撞檔。
        await client.send(new PutObjectCommand({ Bucket: options.bucket, Key: key, Body: body, ContentLength: size, ContentType: contentType, IfNoneMatch: '*' }));
      } catch (error) {
        body.destroy();
        if (error?.name === 'PreconditionFailed' || error?.$metadata?.httpStatusCode === 412) {
          await rm(tempPath, { force: true });
          return false;
        }
        throw error;
      }
      await rm(tempPath, { force: true });
      return true;
    },
    async remove(key) {
      await ensureBucket();
      await client.send(new DeleteObjectCommand({ Bucket: options.bucket, Key: key }));
    },
    async open(key) {
      await ensureBucket();
      let size;
      try {
        size = Number((await client.send(new HeadObjectCommand({ Bucket: options.bucket, Key: key }))).ContentLength ?? 0);
      } catch (error) {
        if (error?.name === 'NotFound' || error?.$metadata?.httpStatusCode === 404) return null;
        throw error;
      }
      return {
        size,
        stream(range) {
          // S3 回應是非同步取得，先回傳 PassThrough 讓呼叫端可以立即 pipe。
          const output = new PassThrough();
          client
            .send(new GetObjectCommand({ Bucket: options.bucket, Key: key, ...(range ? { Range: `bytes=${range.start}-${range.end}` } : {}) }))
            .then((object) => object.Body.pipe(output))
            .catch((error) => output.destroy(error));
          return output;
        },
      };
    },
  };
}
