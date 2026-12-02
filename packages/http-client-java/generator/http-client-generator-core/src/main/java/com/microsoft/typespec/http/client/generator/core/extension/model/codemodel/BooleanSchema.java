// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

package com.microsoft.typespec.http.client.generator.core.extension.model.codemodel;

/**
 * Represents a boolean schema.
 */
public class BooleanSchema extends PrimitiveSchema {
    private String encode;

    /**
     * Creates a new instance of the BooleanSchema class.
     */
    public BooleanSchema() {
        super();
    }

    /**
     * Gets the encoding for the boolean.
     *
     * @return the encoding for the boolean.
     */
    public String getEncode() {
        return encode;
    }

    /**
     * Sets the encoding for the boolean.
     *
     * @param encode the encoding for the boolean.
     */
    public void setEncode(String encode) {
        this.encode = encode;
    }

    @Override
    public String toString() {
        return BooleanSchema.class.getName() + "@" + Integer.toHexString(System.identityHashCode(this)) + "[]";
    }

    @Override
    public int hashCode() {
        return java.util.Objects.hashCode(encode);
    }

    @Override
    public boolean equals(Object other) {
        if (other == this) {
            return true;
        }

        return other instanceof BooleanSchema && java.util.Objects.equals(encode, ((BooleanSchema) other).encode);
    }
}
