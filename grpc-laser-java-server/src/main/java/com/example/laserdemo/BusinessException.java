package com.example.laserdemo;

import com.example.laser.v1.ErrorCode;
import com.example.laser.v1.Status;

/** 可直接返回给客户端的业务错误，不代表传输失败。 */
public final class BusinessException extends RuntimeException {
    private static final long serialVersionUID = 1L;
    private final ErrorCode code;
    private final String field;

    public BusinessException(ErrorCode code, String message) {
        this(code, message, "");
    }

    public BusinessException(ErrorCode code, String message, String field) {
        super(message);
        this.code = code;
        this.field = field;
    }

    public Status toStatus() {
        return Status.newBuilder().setCode(code)
            .setMessage(getMessage().substring(0, Math.min(512, getMessage().length())))
            .setField(field.substring(0, Math.min(128, field.length()))).build();
    }
}
