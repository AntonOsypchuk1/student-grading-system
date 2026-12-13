import axios, {type AxiosError, type InternalAxiosRequestConfig} from "axios";

// Per-request state, not an unsupported custom property on AxiosDefaults.
type RetryableRequest = InternalAxiosRequestConfig & { sgsRetried?: boolean };
const transientStatuses = new Set([408, 502, 503, 504]);
const transientCodes = new Set(["ERR_NETWORK", "ECONNABORTED", "ETIMEDOUT"]);

const api = axios.create({
  baseURL: "/api",
  headers: {
    "Content-Type": "application/json",
  },
  withCredentials: true,
});

api.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const config: RetryableRequest | undefined = error.config;
    const method = config?.method?.toUpperCase();
    const status = error.response?.status;
    const transient = status === undefined
      ? transientCodes.has(error.code ?? "")
      : transientStatuses.has(status);

    // Never replay writes (including document upload and paid analysis),
    // authorization/validation errors, or cancelled requests automatically.
    if (!config || config.sgsRetried || (method !== "GET" && method !== "HEAD") ||
        !transient || axios.isCancel(error) || config.signal?.aborted) {
      return Promise.reject(error);
    }

    config.sgsRetried = true;
    await new Promise(resolve => setTimeout(resolve, 1000));
    if (config.signal?.aborted) {
      return Promise.reject(error);
    }
    return api(config);
  }
);

api.interceptors.request.use((config) => {
  const token = localStorage.getItem("accessToken");
  if (token) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  // Do not log authorization headers, request bodies or student data.
  return config;
});

export default api;
