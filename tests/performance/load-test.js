
import http from 'k6/http';
import { check, sleep } from 'k6';

export const options = {
    insecureSkipTLSVerify: true,

    summaryTrendStats: [
        'avg', 'min', 'med', 'max',
        'p(90)', 'p(95)', 'p(99)'
    ],
};

const baseUrl = __ENV.SGS_BASE_URL;
const token = __ENV.SGS_TOKEN;
const assignmentId = __ENV.SGS_ASSIGNMENT_ID;
const jobId = __ENV.SGS_JOB_ID;

if (!baseUrl || !token || !assignmentId || !jobId) {
    throw new Error('Missing SGS environment variables');
}

const params = {
    headers: {
        Authorization: `Bearer ${token}`,
        Accept: 'application/json',
    },
};

const endpoints = [
    {
        name: 'Get assignment',
        path: `/api/assignments/${assignmentId}`,
    },
    {
        name: 'Get evaluation status',
        path: `/api/atomic-evaluations/${jobId}`,
    },
    {
        name: 'Get evaluation result',
        path: `/api/atomic-evaluations/${jobId}/result`,
    },
];

export default function () {
    for (const endpoint of endpoints) {
        const response = http.get(
            `${baseUrl}${endpoint.path}`,
            {
                ...params,
                redirects: 0,
                tags: { name: endpoint.name },
            }
        );

        check(response, {
            [`${endpoint.name}: status 200`]:
                (r) => r.status === 200,
            [`${endpoint.name}: JSON response`]:
                (r) => (r.headers['Content-Type'] || '')
                    .includes('application/json'),
        });
    }

    sleep(1);
}
