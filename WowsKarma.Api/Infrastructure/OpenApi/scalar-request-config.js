export default {
    customFetch(input, init) {
        const request = new Request(input, init);
        const authorization = request.headers.get('Authorization');

        // Scalar generates an empty Bearer header when its token field is blank.
        // Let the API use the browser session while preserving any entered token.
        if (new URL(request.url).origin === window.location.origin && /^Bearer$/i.test(authorization ?? '')) {
            const headers = new Headers(request.headers);
            headers.delete('Authorization');
            return fetch(request, { headers });
        }

        return fetch(request);
    },
};
